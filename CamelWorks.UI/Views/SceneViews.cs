using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using CamelWorks.Core.Abstractions;
using CamelWorks.Core.Appearance;
using CamelWorks.Core.Identity;
using CamelWorks.Core.Project;
using CamelWorks.Core.Sets;
using CamelWorks.Core.Store;
using CamelWorks.Nav;
using Autodesk.Navisworks.Api;

namespace CamelWorks.UI.Views
{
    /// <summary>
    /// Scene Kit: the appearance layers of each viewpoint.
    ///
    /// Master and detail. The left pane lists the viewpoints, the right lists the layers of the one
    /// selected, and every verb in the right pane acts on that viewpoint. A viewpoint is the unit
    /// the user works in, so it is the thing being selected; there is no separate object to make
    /// first and assign afterwards.
    /// </summary>
    public static class SceneViews
    {
        /// <summary>The viewpoints and their layers.</summary>
        public static UIElement Layers() => new LayersScreen().Build();

        /// <summary>
        /// Resolving a layer's target against the host.
        ///
        /// Cached by the expression's own description, because one fold asks for every layer's
        /// target and two layers aimed at the same set would otherwise each run the search.
        /// </summary>
        internal sealed class HostResolver : ILayerResolver
        {
            private readonly Session _session;

            private readonly Dictionary<string, IReadOnlyCollection<ElementKey>> _found =
                new Dictionary<string, IReadOnlyCollection<ElementKey>>(StringComparer.Ordinal);

            internal HostResolver(Session session) => _session = session;

            public IReadOnlyCollection<ElementKey> Resolve(LayerTarget target)
            {
                if (target == null) throw new ArgumentNullException(nameof(target));
                if (target.Expression == null) return target.Keys;

                var signature = target.Expression.Describe();

                if (_found.TryGetValue(signature, out var already)) return already;

                var outcome = _session.Search.Run(DnfCompiler.Compile(target.Expression));
                _found[signature] = outcome.Keys;
                return outcome.Keys;
            }
        }

        /// <summary>One row of the viewpoint pane.</summary>
        private sealed class Scene
        {
            internal Scene(string? id, string name, string? folder, bool hasOverrides, int layers)
            {
                Id = id;
                Name = name;
                Folder = folder;
                HasOverrides = hasOverrides;
                Layers = layers;
            }

            /// <summary>The viewpoint's host id, or null for the plain 3D view.</summary>
            internal string? Id { get; }

            internal string Name { get; }

            internal string? Folder { get; }

            /// <summary>True when the viewpoint carries appearance overrides of its own.</summary>
            internal bool HasOverrides { get; }

            /// <summary>How many layers this scene holds.</summary>
            internal int Layers { get; }
        }

        private sealed class LayersScreen
        {
            private readonly List<AppearanceLayer> _layers = new List<AppearanceLayer>();
            private readonly List<Scene> _scenes = new List<Scene>();
            private readonly SceneCache _cache = new SceneCache();

            private readonly Panel _detail = Ui.Stack();
            private readonly Panel _said = Ui.Stack();
            private readonly Panel _foot = Ui.Stack();

            /// <summary>The viewpoint on screen, or null for the plain 3D view.</summary>
            private string? _at;

            private ListView? _views;

            internal UIElement Build()
            {
                var session = Host.Current;

                if (session == null)
                    return Bench.Surface(null, null, Ui.Stack(Ui.Empty("No model is open.", Host.NoModel)));

                Reload(session);
                RedrawDetail(session);
                RedrawFoot(session);

                var left = Bench.Pane("Viewpoints", null, ViewList(session), null, scrolls: false);
                var right = Bench.Pane("Layers", null, Ui.Scroll(_detail), null, scrolls: false);

                // The viewpoint names are one column and want less room than the layer rows, which
                // carry a name, what the layer covers and what it does to it.
                return Bench.Split(null, left, right, _foot, 320);
            }

            /// <summary>Read the scenes and the layers of the one on screen.</summary>
            private void Reload(Session session)
            {
                var store = session.Store.Section(ProjectStore.LayersSection);

                _scenes.Clear();

                _scenes.Add(new Scene(null, "Default 3D view", null, false,
                                      StackLibrary.Read(store, null).Count));

                foreach (var view in session.Viewpoints.All())
                    _scenes.Add(new Scene(view.Id, view.Name, view.Folder, view.HasOverrides,
                                          StackLibrary.Read(store, view.Id).Count));

                _layers.Clear();
                _layers.AddRange(StackLibrary.Read(store, _at));
            }

            private UIElement ViewList(Session session)
            {
                var rows = _scenes.Select(s => new TableRow(s, s.Name,
                                                               s.Layers == 0
                                                                   ? string.Empty
                                                                   : s.Layers.ToString(CultureInfo.InvariantCulture))
                {
                    // Marked where the viewpoint carries overrides of its own, which is where a
                    // scan will find something. The flag comes off the viewpoint's own record, so
                    // saying so costs no walk.
                    Tone = s.HasOverrides ? Tone.Warn : Tone.Plain,
                    Filed = s.Folder,
                }).ToList();

                var table = Ui.Table(rows, ("Viewpoint", 0), ("Layers", 60));

                table.SelectionChanged += (_, __) =>
                {
                    if (table.SelectedItem is TableRow row && row.Source is Scene picked)
                    {
                        _at = picked.Id;
                        Reload(session);
                        RedrawDetail(session);
                        RedrawFoot(session);
                    }
                };

                _views = table;

                var at = rows.FirstOrDefault(r => r.Source is Scene s && s.Id == _at);
                if (at != null) table.SelectedItem = at;

                return Bench.Listing(table, null, null);
            }

            private string SceneName() =>
                _scenes.FirstOrDefault(s => s.Id == _at)?.Name ?? "Default 3D view";

            private void RedrawDetail(Session session)
            {
                _detail.Children.Clear();
                _said.Children.Clear();

                _detail.Children.Add(Ui.Eyebrow(SceneName()));

                _detail.Children.Add(Adding(session));
                _detail.Children.Add(Scanning(session));
                _detail.Children.Add(Files(session));

                if (_layers.Count == 0)
                {
                    _detail.Children.Add(Ui.Empty(
                        "No layers in this viewpoint yet.",
                        "Scan it for the overrides already in the model, and add the ones you want "
                        + "as layers."));

                    _detail.Children.Add(Ui.Loose(_said));
                    return;
                }

                var rows = _layers.Select(Row).ToList();

                var table = Ui.Table(rows, ("Layer", 0), ("Covers", 70), ("Rule", 120));

                _detail.Children.Add(Ui.Picking(table,
                    new Ui.OnPicked("Turn {n} off", (picked, say) => Turn(session, picked, false, say)),
                    new Ui.OnPicked("Turn {n} on", (picked, say) => Turn(session, picked, true, say)),
                    new Ui.OnPicked("Move {n} up", (picked, say) => Move(session, picked, -1, say)),
                    new Ui.OnPicked("Move {n} down", (picked, say) => Move(session, picked, 1, say)),
                    new Ui.OnPicked("Remove {n}", (picked, say) => Remove(session, picked, say))));

                _detail.Children.Add(Ui.Note(
                    "Later layers take precedence, so the one at the bottom is what you see. A "
                    + "layer turned off stays in the list and decides nothing."));

                _detail.Children.Add(Ui.Loose(_said));
            }

            private TableRow Row(AppearanceLayer layer)
            {
                var rule = layer.Visible == false
                    ? "Hidden"
                    : string.Join(", ", new[]
                    {
                        layer.Colour?.ToString(),
                        layer.Transparency == null
                            ? null
                            : ((int)Math.Round(layer.Transparency.Value * 100))
                              .ToString(CultureInfo.InvariantCulture) + "% clear",
                    }.Where(part => part != null));

                if (rule.Length == 0) rule = "Decides nothing";

                // Said in the cell rather than by tinting the row. An off layer is not a warning
                // and Tone has no shade that means "still here, deciding nothing".
                if (!layer.IsEnabled) rule += "  ·  off";

                return new TableRow(layer, layer.Name, layer.Target.Description, rule)
                {
                    Filed = layer.Group,
                };
            }

            /// <summary>
            /// Reading what is already in the model, as the one place a scan starts.
            ///
            /// A saved viewpoint stores each override against the item it was applied to, so
            /// reading one is a short list and no walk at all. The plain 3D view has no such
            /// record, so it has to be walked and the scope is the user's to choose: the whole
            /// federation is one host call per node for its children, and on a large model that is
            /// the slow thing.
            /// </summary>
            private UIElement Scanning(Session session)
            {
                if (_at != null)
                    return Ui.Across(
                        Ui.Button("Scan this viewpoint", () => ScanView(session)),
                        Ui.Small("Reads what the viewpoint records. No walk of the model."));

                var scope = new ComboBox { Width = 190, SelectedIndex = 0 };
                scope.Items.Add("What is selected now");
                scope.Items.Add("The whole model");

                return Ui.Across(
                    Ui.Button("Scan", () => ScanLive(session, scope.SelectedIndex == 1)),
                    scope,
                    Ui.Small("The plain 3D view keeps no record, so this walks the model."));
            }

            /// <summary>
            /// The other ways layers get here: a file of them, or another model's overrides.
            ///
            /// A file of layers is the layers themselves, so it costs nothing to read or write.
            /// Another model's overrides are a different thing: the elements have to be found again
            /// in this model, which is a walk, so it runs behind a progress bar that can be stopped.
            /// </summary>
            private UIElement Files(Session session) =>
                Ui.Across(
                    Ui.Quiet("Import layers", () => Import(session)),
                    Ui.Quiet("Export layers", () => Export(session)),
                    Ui.Quiet("Bring in another model's overrides", () => Bring(session)));

            private void Export(Session session)
            {
                _said.Children.Clear();

                if (_layers.Count == 0)
                {
                    _said.Children.Add(Ui.Line("There are no layers to export.", 0.8));
                    return;
                }

                var path = Ui.AskToSave("Export the layers", "Layers|*.json",
                                        SceneName() + " layers.json");

                if (path == null) return;

                try
                {
                    File.WriteAllText(path, LayerStackJson.Write(_layers).ToJson(indented: true));
                }
                catch (Exception error)
                {
                    _said.Children.Add(Ui.Problem("Could not write it: " + Ui.Describe(error)));
                    return;
                }

                _said.Children.Add(Ui.Done("Exported " + Ui.Count(_layers.Count, "layer") + "."));
            }

            private void Import(Session session)
            {
                _said.Children.Clear();

                var path = Ui.AskToOpen("Import layers", "Layers|*.json");

                if (path == null) return;

                JsonValue json;

                try
                {
                    json = JsonReader.Parse(File.ReadAllText(path));
                }
                catch (Exception error)
                {
                    _said.Children.Add(Ui.Problem("Could not read it: " + Ui.Describe(error)));
                    return;
                }

                // Fresh ids, as a copy between viewpoints gets: an id names a layer within the list
                // it is in, and importing the same file twice would otherwise put two layers with
                // one id in one viewpoint.
                var read = StackLibrary.Copy(LayerStackJson.Read(json), session.NowTicks);

                if (read.Count == 0)
                {
                    _said.Children.Add(Ui.Empty("Nothing to import.",
                                                "That file holds no layers this build can read."));
                    return;
                }

                _layers.AddRange(read);

                Save(session);
                RedrawDetail(session);
                RedrawFoot(session);

                _said.Children.Add(Ui.Done("Imported " + Ui.Count(read.Count, "layer") + "."));
            }

            /// <summary>
            /// Bring the overrides off another model in, as layers.
            ///
            /// For a model that has been revised: the scheme was built against the old one, and the
            /// elements have to be found again by path in this one. Added as layers rather than
            /// written to the model, so they sit in the precedence with everything else and turning
            /// them off puts the model back.
            /// </summary>
            private void Bring(Session session)
            {
                _said.Children.Clear();

                var path = Ui.AskToOpen("Open a saved scheme", "Scheme|*.json");

                if (path == null) return;

                JsonValue json;

                try
                {
                    json = JsonReader.Parse(File.ReadAllText(path));
                }
                catch (Exception error)
                {
                    _said.Children.Add(Ui.Problem("Could not read it: " + Ui.Describe(error)));
                    return;
                }

                var refusal = AppearanceSnapshot.Refuses(json);

                if (refusal != null) { _said.Children.Add(Ui.Problem(refusal)); return; }

                var snapshot = AppearanceSnapshot.FromJson(json);
                var options = new TransferOptions();

                Ui.Run(_said, job =>
                {
                    job.Say("Looking for those elements in this model...");

                    var here = new List<KeyValuePair<ElementKey, string?>>();

                    foreach (var item in session.Model.Traverse(TraversalScope.WholeDocument))
                    {
                        if (!job.Step(here.Count, "elements listed")) return;
                        if (!item.HasGeometry) continue;

                        here.Add(new KeyValuePair<ElementKey, string?>(
                            item.Key, string.Join(AppearanceEntry.PathSeparator, item.TreePath)));
                    }

                    var match = AppearanceTransfer.Match(snapshot, here, options);

                    _said.Children.Add(Ui.Line(match.Explain(), 1, true));

                    var made = AppearanceTransfer.Layers(match, options,
                        "brought-" + session.NowTicks.ToString(CultureInfo.InvariantCulture),
                        snapshot.Note ?? "Brought in");

                    if (made.Count == 0)
                    {
                        _said.Children.Add(Ui.Empty("Nothing to bring in.",
                            "None of that scheme's elements are in this model."));
                        return;
                    }

                    _layers.AddRange(made);

                    Save(session);
                    RedrawDetail(session);
                    RedrawFoot(session);

                    _said.Children.Add(Ui.Done("Added " + Ui.Count(made.Count, "layer") + "."));
                });
            }


            /// <summary>
            /// Making a layer by hand: what it is called, what it does, and what it covers.
            ///
            /// What it covers is chosen by which button is pressed rather than by a mode set
            /// first, so the act and the target are one press. The sets are the host's own, listed
            /// with their folder and whether each re-runs, and more than one can be picked: the
            /// target is then the union of them, which is Or over InSet. An And of them would be
            /// the intersection, which is almost never what picking several sets means.
            /// </summary>
            private UIElement Adding(Session session)
            {
                var name = Ui.Text(string.Empty, "Ducts amber", null, 180);
                var group = Ui.Text(string.Empty, "none", null, 130);
                var colour = Ui.Text(string.Empty, "#f59e0b", null, 100);
                var clear = Ui.Text(string.Empty, "0", null, 70);
                var seen = Ui.Choice(new[] { "Leave it", "Hide it", "Show it" }, "Leave it", null, 110);

                var find = Ui.Text(string.Empty, "Find a set", null, 180);
                var sets = Ui.Stack();

                // HasSearch, not a null test on Search. Search throws on a set that has none -
                // "Invalid operation when '!HasSearch'" - so reading it to tell the two kinds
                // apart takes down whatever is reading it. The two places in Nav that do test it
                // for null are inside a try, which is why they survive.
                static string Kind(SelectionSet set)
                {
                    try
                    {
                        return set.HasSearch ? "Search" : "Selection";
                    }
                    catch (Exception)
                    {
                        // A set the host will not describe. Listed without a kind rather than
                        // dropped: it is still a set somebody can aim a layer at.
                        return "-";
                    }
                }

                void Fill()
                {
                    sets.Children.Clear();

                    var needle = (find.Text ?? string.Empty).Trim();

                    List<TableRow> rows;

                    try
                    {
                        rows = session.Model.SetsInFolders()
                            .Where(s => needle.Length == 0
                                        || s.Set.DisplayName.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0
                                        || s.Folder.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0)
                            .Select(s => new TableRow(s, s.Set.DisplayName, Kind(s.Set),
                                                      s.Folder.Length == 0 ? "-" : s.Folder))
                            .ToList();
                    }
                    catch (Exception error)
                    {
                        // The list of sets must never be what stops the screen opening. The form
                        // above it still makes a layer from the selection.
                        sets.Children.Add(Ui.Problem("Could not list the sets: " + Ui.Describe(error)));
                        return;
                    }

                    if (rows.Count == 0)
                    {
                        sets.Children.Add(Ui.Empty("No set matches that.",
                            "Selection and search sets come from the host's own Sets window."));
                        return;
                    }

                    var table = Ui.Table(rows, ("Set", 0), ("Kind", 80), ("Folder", 110));

                    sets.Children.Add(Ui.Picking(table,
                        new Ui.OnPicked("Add a layer covering {n}",
                                        (picked, say) => AddFromSets(session, picked, name, group,
                                                                     colour, clear, seen, say))));
                }

                find.TextChanged += (_, __) => Fill();
                Fill();

                // Not a fold. One fold per surface is the law here and the layer list is the
                // surface's own, so the form that makes a layer stays open beside it.
                return Bench.Group("Add a layer",
                    Ui.Field("Name", name),
                    Ui.Field("Group", group, "Layers sharing a name sit under one heading."),
                    Ui.Field("Colour", colour, "#rrggbb, or empty to leave the colour alone."),
                    Ui.Field("Transparency", clear, "0 to 1, where 1 is invisible."),
                    Ui.Field("Visibility", seen),
                    Ui.Across(Ui.Button("Add a layer covering the selection",
                                        () => AddFromSelection(session, name, group, colour, clear, seen))),
                    Ui.Rule(),
                    Ui.Eyebrow("Or pick the sets it covers"),
                    Ui.Across(find),
                    sets);
            }

            /// <summary>
            /// The rule the form describes, or a reason it cannot be read.
            ///
            /// A layer that decides nothing is refused rather than added: it would sit in the list
            /// looking like it does something and change nothing when applied.
            /// </summary>
            private static string? Rule(TextBox colour, TextBox clear, ComboBox seen,
                                        AppearanceLayer onto)
            {
                var ink = (colour.Text ?? string.Empty).Trim();

                if (ink.Length > 0)
                {
                    if (!Colour.TryParse(ink, out var parsed)) return "That is not a colour: " + ink;
                    onto.Colour = parsed;
                }

                var thin = (clear.Text ?? string.Empty).Trim();

                if (thin.Length > 0)
                {
                    if (!double.TryParse(thin, System.Globalization.NumberStyles.Float,
                                         CultureInfo.InvariantCulture, out var value)
                        || value < 0 || value > 1)
                        return "Transparency is a number from 0 to 1, not: " + thin;

                    if (value > 0) onto.Transparency = value;
                }

                var how = seen.SelectedItem as string;

                if (how == "Hide it") onto.Visible = false;
                else if (how == "Show it") onto.Visible = true;

                if (onto.IsEmpty)
                    return "That layer would decide nothing. Give it a colour, a transparency, or "
                           + "hide what it covers.";

                return null;
            }

            private AppearanceLayer? Made(Session session, TextBox name, TextBox group,
                                          LayerTarget target, Panel say)
            {
                var called = (name.Text ?? string.Empty).Trim();

                if (called.Length == 0)
                {
                    say.Children.Add(Ui.Problem("Give the layer a name."));
                    return null;
                }

                var layer = new AppearanceLayer(
                    "layer-" + session.NowTicks.ToString(CultureInfo.InvariantCulture)
                    + "-" + _layers.Count.ToString(CultureInfo.InvariantCulture),
                    called, target);

                var folder = (group.Text ?? string.Empty).Trim();
                if (folder.Length > 0) layer.Group = folder;

                return layer;
            }

            private void Keep(Session session, AppearanceLayer layer, Panel say)
            {
                _layers.Add(layer);

                Save(session);
                RedrawDetail(session);
                RedrawFoot(session);

                say.Children.Add(Ui.Done("Added " + layer.Name + ", covering "
                                         + layer.Target.Description + "."));
            }

            private void AddFromSelection(Session session, TextBox name, TextBox group,
                                          TextBox colour, TextBox clear, ComboBox seen)
            {
                _said.Children.Clear();

                var keys = session.Model.SelectedKeys();

                if (keys.Count == 0)
                {
                    _said.Children.Add(Ui.Problem("Select something in the model first."));
                    return;
                }

                var layer = Made(session, name, group,
                                 LayerTarget.Elements(keys, Ui.Count(keys.Count, "element")),
                                 _said);

                if (layer == null) return;

                var refusal = Rule(colour, clear, seen, layer);

                if (refusal != null) { _said.Children.Add(Ui.Problem(refusal)); return; }

                Keep(session, layer, _said);
            }

            private void AddFromSets(Session session, IReadOnlyList<object> picked, TextBox name,
                                     TextBox group, TextBox colour, TextBox clear, ComboBox seen,
                                     Panel say)
            {
                var chosen = picked.OfType<SetInFolder>().ToList();

                if (chosen.Count == 0) return;

                // Or, not And: picking two sets means everything in either, and IncludeSets are
                // intersected within one clause.
                var parts = chosen
                    .Select(s => SetExpression.InSet(s.Set.DisplayName, s.Set.DisplayName))
                    .ToArray();

                var target = LayerTarget.Set(
                    parts.Length == 1 ? parts[0] : SetExpression.Or(parts),
                    chosen.Count == 1
                        ? chosen[0].Set.DisplayName
                        : Ui.Count(chosen.Count, "set"));

                var layer = Made(session, name, group, target, say);

                if (layer == null) return;

                var refusal = Rule(colour, clear, seen, layer);

                if (refusal != null) { say.Children.Add(Ui.Problem(refusal)); return; }

                Keep(session, layer, say);
            }

            private void ScanView(Session session)
            {
                _said.Children.Clear();

                var report = session.Viewpoints.ReadOrigins(_at!);

                if (report == null)
                {
                    _said.Children.Add(Ui.Line(session.Viewpoints.LastProblem
                                               ?? "The host would not report that viewpoint.", 0.8));
                    return;
                }

                Adopt(session, report);
            }

            private void ScanLive(Session session, bool whole)
            {
                _said.Children.Clear();

                var scope = whole ? TraversalScope.WholeDocument : TraversalScope.CurrentSelection;

                Ui.Run(_said, job =>
                {
                    var reading = _cache.Read(session.View, scope, SceneCache.LiveScene,
                                              session.Model.Generation, session.NowTicks, true,
                                              seen => job.Step(seen, "nodes looked at"));

                    if (reading == null)
                    {
                        _said.Children.Add(Ui.Line("Stopped. Nothing was read.", 0.8));
                        return;
                    }

                    Adopt(session, reading.Report);
                });
            }

            /// <summary>
            /// Turn what a scan found into layers, one per place an override was applied.
            ///
            /// Shallowest first, because the list is held bottom-first and the last layer wins. A
            /// scan reports deepest first, which is the reading order and the opposite of the
            /// applying one: the other way round, a storey-wide colour would sit above the one
            /// somebody put on a branch inside it.
            /// </summary>
            private void Adopt(Session session, OriginReport report)
            {
                var made = 0;

                foreach (var found in report.Origins.OrderBy(o => o.Origin.Depth))
                {
                    var layer = found.Origin.AsLayer(
                        new[] { found.Item.Key },
                        "scanned-" + session.NowTicks.ToString(CultureInfo.InvariantCulture)
                        + "-" + made.ToString(CultureInfo.InvariantCulture),
                        found.Path);

                    _layers.Add(layer);
                    made++;
                }

                if (made == 0)
                {
                    _said.Children.Add(Ui.Line("Nothing in this scene carries an override.", 0.8));
                    return;
                }

                Save(session);
                RedrawDetail(session);
                RedrawFoot(session);

                _said.Children.Add(Ui.Done("Added " + Ui.Count(made, "layer") + " from the scan."));
            }

            private void Turn(Session session, IReadOnlyList<object> picked, bool on, Panel say)
            {
                foreach (var layer in picked.OfType<AppearanceLayer>()) layer.IsEnabled = on;

                Save(session);
                RedrawDetail(session);
                RedrawFoot(session);

                say.Children.Add(Ui.Line(
                    "Turned " + Ui.Count(picked.Count, "layer") + (on ? " on." : " off."), 0.8));
            }

            private void Move(Session session, IReadOnlyList<object> picked, int by, Panel say)
            {
                // One at a time, in the direction of travel, so moving two adjacent layers does not
                // have them swap past each other.
                var order = by < 0
                    ? picked.OfType<AppearanceLayer>().OrderBy(l => _layers.IndexOf(l)).ToList()
                    : picked.OfType<AppearanceLayer>().OrderByDescending(l => _layers.IndexOf(l)).ToList();

                var moved = 0;

                foreach (var layer in order)
                {
                    var from = _layers.IndexOf(layer);
                    var to = from + by;

                    if (from < 0 || to < 0 || to >= _layers.Count) continue;

                    _layers.RemoveAt(from);
                    _layers.Insert(to, layer);
                    moved++;
                }

                if (moved == 0)
                {
                    say.Children.Add(Ui.Line("Already as far as it goes.", 0.8));
                    return;
                }

                Save(session);
                RedrawDetail(session);
                RedrawFoot(session);
            }

            private void Remove(Session session, IReadOnlyList<object> picked, Panel say)
            {
                foreach (var layer in picked.OfType<AppearanceLayer>()) _layers.Remove(layer);

                Save(session);
                RedrawDetail(session);
                RedrawFoot(session);

                say.Children.Add(Ui.Line("Removed " + Ui.Count(picked.Count, "layer") + ".", 0.8));
            }

            private void Save(Session session)
            {
                StackLibrary.Write(session.Store.Section(ProjectStore.LayersSection), _at, _layers);
                session.Store.Save();
            }

            private void RedrawFoot(Session session)
            {
                _foot.Children.Clear();

                if (_layers.Count == 0) return;

                _foot.Children.Add(Ui.Foot(
                    Ui.Primary("Apply to the model", () => Apply(session)),
                    Ui.Quiet("Explain", () => Explain(session)),
                    Ui.Small(Ui.Count(_layers.Count, "layer") + " on " + SceneName()
                             + ". Nothing is written until you apply it.")));
            }

            private void Apply(Session session)
            {
                _said.Children.Clear();

                var fold = AppearanceStack.Fold(_layers, new HostResolver(session));

                var current = session.View.ReadAppearance(
                    fold.Elements.Select(e => e.Key).ToList());
                var plan = AppearancePlanner.Plan(fold, current);

                if (plan.IsEmpty)
                {
                    _said.Children.Add(Ui.Line("The model already looks the way these layers say "
                                               + "it should.", 0.8));
                    return;
                }

                if (plan.Clear.Count > 0) session.View.ClearOverrides(plan.Clear);
                if (plan.Hide.Count > 0) session.View.SetVisible(plan.Hide, false);
                if (plan.Show.Count > 0) session.View.SetVisible(plan.Show, true);

                foreach (var batch in plan.Colours) session.View.SetColour(batch.Keys, batch.Colour);

                foreach (var batch in plan.Transparencies)
                    session.View.SetTransparency(batch.Keys, batch.Transparency);

                // The live scene is no longer the one that was read, whichever scene's layers went
                // on, because applying writes to the document and not to a viewpoint.
                _cache.Forget(SceneCache.LiveScene);

                _said.Children.Add(Ui.Done(plan.Explain()));

                session.Record(ActivityKind.Appearance,
                               "applied " + Ui.Count(_layers.Count, "layer") + " on " + SceneName());
            }

            private void Explain(Session session)
            {
                _said.Children.Clear();

                var selected = session.Model.SelectedKeys();

                if (selected.Count == 0)
                {
                    _said.Children.Add(Ui.Line("Select something in the model first.", 0.8));
                    return;
                }

                var fold = AppearanceStack.Fold(_layers, new HostResolver(session));
                var appearance = fold.For(selected[0]);

                _said.Children.Add(Ui.Line(
                    appearance == null ? "No layer here covers it." : appearance.Explain(), 0.85));
            }
        }
    }
}
