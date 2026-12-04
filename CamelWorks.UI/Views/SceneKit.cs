using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows;
using System;
using CamelWorks.Core.Abstractions;
using CamelWorks.Core.Appearance;
using CamelWorks.Core.Identity;
using CamelWorks.Core.Project;
using CamelWorks.Core.Sets;
using CamelWorks.Core.Store;
using CamelWorks.Nav;

namespace CamelWorks.UI.Views
{
    /// <summary>
    /// View Manager: the appearance layers of each viewpoint.
    ///
    /// Built to the approved boards. The main page lists the viewpoints beside the layers of the
    /// one selected. Three pages are reached from it and return to it: add or edit a layer, scan a
    /// viewpoint, and copy layers from another viewpoint.
    /// </summary>
    public static class SceneKit
    {
        /// <summary>The Layers tab.</summary>
        public static UIElement Layers() => new KitScreen().Build();

        /// <summary>
        /// The Settings tab: what the Layers tab does when Navisworks moves to another viewpoint.
        /// Saved in the project file with the layers.
        /// </summary>
        public static UIElement Settings()
        {
            var session = Host.Current;

            if (session == null)
                return Ui.Stack(Ui.Empty("No model is open.", Host.NoModel));

            var said = new StackPanel();

            var chosen = KitScreen.ReadFollow(session);
            var follow = Ui.Choice(KitScreen.FollowChoices, chosen, pick =>
            {
                chosen = pick;
                said.Children.Clear();
            }, 220);

            var save = Ui.Primary("Save the settings", () =>
            {
                KitScreen.SetFollow(session, chosen);
                said.Children.Clear();
                said.Children.Add(Ui.Done("Saved."));
            });
            save.HorizontalAlignment = HorizontalAlignment.Left;
            follow.HorizontalAlignment = HorizontalAlignment.Left;

            var caption = KitLook.Lbl("On viewpoint change");
            caption.Margin = new Thickness(0, 0, 0, 4);

            var help = KitLook.Hint("Show its layers: the Layers tab moves to the viewpoint Navisworks is on.\n"
                                    + "Show and apply: the same, and its layers are applied to the model.\n"
                                    + "Do nothing: the Layers tab stays where it is.");
            help.Margin = new Thickness(0, 6, 0, 0);

            var title = KitLook.Title("Settings");
            var lede = KitLook.Hint("Saved in the project file, with the layers.");
            lede.Margin = new Thickness(0, 2, 0, 14);

            return KitLook.Narrow(Ui.Stack(title, lede,
                KitLook.Box(KitLook.Caps("Layers"), Ui.Stack(caption, follow, help), save, Ui.Loose(said))));
        }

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

                var plan = DnfCompiler.Compile(target.Expression);
                var outcome = _session.Search.Run(plan);

                // Everything is geometry already, and holding every element costs more than it saves.
                if (plan.MatchesEverything)
                {
                    _found[signature] = outcome.Keys;
                    return outcome.Keys;
                }

                // Reduced to geometry, as a selection is. A set naming a file, a layer or a group
                // otherwise hands the stack nodes it cannot read back, and the layer never takes.
                var keys = _session.Model.LeafKeys(outcome.Items.Cast<Autodesk.Navisworks.Api.ModelItem>());

                _found[signature] = keys;
                return keys;
            }
        }

        /// <summary>One viewpoint, as the list shows it.</summary>
        private sealed class KitScene
        {
            internal KitScene(string? id, string name, string? folder, bool hasOverrides, int layers)
            {
                Id = id;
                Name = name;
                Folder = folder;
                HasOverrides = hasOverrides;
                Layers = layers;
            }

            /// <summary>The viewpoint's host id, or null for the default 3D view.</summary>
            internal string? Id { get; }

            internal string Name { get; }

            internal string? Folder { get; }

            /// <summary>True when the viewpoint carries appearance overrides of its own.</summary>
            internal bool HasOverrides { get; }

            internal int Layers { get; }
        }

        /// <summary>The pieces the boards are drawn from, in the skin's own tokens.</summary>
        internal static class KitLook
        {
            internal static TextBlock Caps(string text) => new TextBlock { Text = text }.Wearing("Caps");

            internal static TextBlock Lbl(string text) => new TextBlock { Text = text }.Wearing("Lbl");

            internal static TextBlock Title(string text) => new TextBlock { Text = text }.Wearing("Title");

            internal static TextBlock Body(string text) =>
                new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis }.Wearing("Body");

            internal static TextBlock Mono(string text) =>
                new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis }.Wearing("Mono");

            internal static TextBlock Hint(string text) =>
                new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }.Wearing("Hint");

            /// <summary>A card with no padding, so a pane header can run edge to edge.</summary>
            internal static Border Card(UIElement child)
            {
                var card = new Border { Child = child }.Wearing("CardStyle");
                card.Padding = new Thickness(0);
                return card;
            }

            /// <summary>A card with its own padding, for a group of fields.</summary>
            internal static Border Box(params UIElement?[] children)
            {
                var stack = new StackPanel();

                foreach (var child in children)
                {
                    if (child == null) continue;
                    if (child is FrameworkElement element && stack.Children.Count > 0)
                        element.Margin = new Thickness(0, 10, 0, 0);
                    stack.Children.Add(child);
                }

                return new Border { Child = stack }.Wearing("CardStyle");
            }

            internal static Border Pill(string text)
            {
                var label = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold };
                label.Tint(TextBlock.ForegroundProperty, "BlueTx");

                var pill = new Border
                {
                    Child = label,
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(8, 1, 8, 2),
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                };

                pill.Tint(Border.BackgroundProperty, "BlueBg");
                return pill;
            }

            /// <summary>A pane's header: what it holds on the left, its verbs on the right.</summary>
            internal static Border Head(UIElement left, UIElement? verbs)
            {
                var dock = new DockPanel { LastChildFill = true };

                if (verbs != null)
                {
                    DockPanel.SetDock(verbs, Dock.Right);
                    dock.Children.Add(verbs);
                }

                dock.Children.Add(left);

                var head = new Border
                {
                    Child = dock,
                    MinHeight = 40,
                    Padding = new Thickness(12, 4, 6, 4),
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    CornerRadius = new CornerRadius(9, 9, 0, 0),
                };

                head.Tint(Border.BackgroundProperty, "Card2");
                head.Tint(Border.BorderBrushProperty, "Bd");
                return head;
            }

            /// <summary>A band across a pane, ruled underneath.</summary>
            internal static Border Band(UIElement child, bool ruledAbove = false)
            {
                var band = new Border
                {
                    Child = child,
                    Padding = new Thickness(12, 8, 12, 8),
                    BorderThickness = ruledAbove ? new Thickness(0, 1, 0, 0) : new Thickness(0, 0, 0, 1),
                };

                band.Tint(Border.BorderBrushProperty, "Bd");
                return band;
            }

            /// <summary>The layer's own colour, or an empty well for one that hides or decides none.</summary>
            internal static Border Swatch(Colour? colour, bool hidden)
            {
                var swatch = new Border
                {
                    Width = 14,
                    Height = 14,
                    CornerRadius = new CornerRadius(4),
                    BorderThickness = new Thickness(1),
                    VerticalAlignment = VerticalAlignment.Center,
                };

                swatch.Tint(Border.BorderBrushProperty, "BdStrong");

                if (colour != null && !hidden)
                    swatch.Background = new SolidColorBrush(
                        Color.FromRgb(colour.Value.R, colour.Value.G, colour.Value.B));
                else
                    swatch.Tint(Border.BackgroundProperty, "Well");

                return swatch;
            }

            /// <summary>
            /// The board's symbol in front of a button's caption.
            ///
            /// The caption stays the button's name, so a screen reader and the tooltip read the
            /// same words the button showed before it had a symbol.
            /// </summary>
            internal static T Glyphed<T>(T button, string glyph, bool onAccent = false) where T : Button
            {
                var caption = button.Content as string ?? string.Empty;
                var text = new TextBlock { Text = caption, VerticalAlignment = VerticalAlignment.Center };

                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(Ui.Glyph(glyph, 15, onAccent ? "Card" : "Muted", new Thickness(0, 0, 6, 0)));
                row.Children.Add(text);

                button.Content = row;
                AutomationProperties.SetName(button, caption);
                return button;
            }

            internal static StackPanel Across(params UIElement?[] children)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };

                foreach (var child in children)
                {
                    if (child == null) continue;
                    if (child is FrameworkElement element && row.Children.Count > 0)
                        element.Margin = new Thickness(8, 0, 0, 0);
                    row.Children.Add(child);
                }

                return row;
            }

            internal static Grid Rows(params GridLength[] heights)
            {
                var grid = new Grid();
                foreach (var height in heights) grid.RowDefinitions.Add(new RowDefinition { Height = height });
                return grid;
            }

            internal static Grid Columns(params GridLength[] widths)
            {
                var grid = new Grid();
                foreach (var width in widths) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
                return grid;
            }

            internal static T At<T>(T element, int row = 0, int column = 0) where T : UIElement
            {
                Grid.SetRow(element, row);
                Grid.SetColumn(element, column);
                return element;
            }

            internal static GridLength Auto => GridLength.Auto;

            internal static GridLength Fill => new GridLength(1, GridUnitType.Star);

            internal static GridLength Px(double value) => new GridLength(value);

            /// <summary>A page that is a single panel, kept to a readable width and scrolled.</summary>
            internal static UIElement Narrow(UIElement content) =>
                new ScrollViewer
                {
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Content = new Border
                    {
                        Child = content,
                        MaxWidth = 660,
                        Margin = new Thickness(16),
                        HorizontalAlignment = HorizontalAlignment.Center,
                    },
                };
        }

        /// <summary>A host set as the editor lists it, read once when the page opens.</summary>
        private sealed class SetPick
        {
            internal SetPick(string name, string folder, string kind, string items)
            {
                Name = name;
                Folder = folder;
                Kind = kind;
                Items = items;
            }

            internal string Name { get; }

            internal string Folder { get; }

            /// <summary>"Search", "Selection", or "-" for a set the host would not describe.</summary>
            internal string Kind { get; }

            internal string Items { get; }

            /// <summary>Folder and name together: two sets may share a name in different folders.</summary>
            internal string Trail => Folder.Length == 0 ? Name : Folder + "/" + Name;
        }

        /// <summary>The tab: which page is up, and what every page shares.</summary>
        private sealed class KitScreen
        {
            internal const string FollowKey = "follow";

            private static readonly string[] Follows = { "Show its layers", "Show and apply", "Do nothing" };

            private readonly ContentControl _host = new ContentControl();
            private readonly List<AppearanceLayer> _layers = new List<AppearanceLayer>();
            private readonly List<KitScene> _scenes = new List<KitScene>();
            private readonly SceneCache _cache = new SceneCache();
            private readonly HashSet<string> _picked = new HashSet<string>(StringComparer.Ordinal);
            private readonly HashSet<string> _shut = new HashSet<string>(StringComparer.Ordinal);
            private readonly Dictionary<string, int> _covers = new Dictionary<string, int>(StringComparer.Ordinal);

            private Session? _session;
            private Dispatcher? _dispatcher;

            /// <summary>The viewpoint on screen, or null for the default 3D view.</summary>
            private string? _at;

            private string _follow = Follows[0];

            /// <summary>Where the main page reports. Replaced each time the page is drawn.</summary>
            private StackPanel _said = new StackPanel();

            /// <summary>A line for the main page to show when it is next drawn.</summary>
            private UIElement? _carried;

            private bool _onMain;

            internal UIElement Build()
            {
                var session = Host.Current;

                if (session == null)
                    return Ui.Stack(Ui.Empty("No model is open.", Host.NoModel));

                _session = session;
                _dispatcher = Dispatcher.CurrentDispatcher;
                _at = session.Viewpoints.OnViewpoint;
                _follow = ReadFollow(session);

                Reload(session);

                // The viewpoint Navisworks is on may have been removed since; fall back to the
                // default view rather than showing a name that is not in the list.
                if (_scenes.All(s => s.Id != _at))
                {
                    _at = null;
                    Reload(session);
                }

                Watch(session);
                ShowMain();

                return _host;
            }

            private void Show(UIElement page, bool main)
            {
                _onMain = main;
                _host.Content = page;
            }

            internal static JsonValue Section(Session session) =>
                session.Store.Section(ProjectStore.LayersSection);

            private void Reload(Session session)
            {
                var store = Section(session);

                _scenes.Clear();
                _scenes.Add(new KitScene(null, "Default 3D view", null, false,
                                         StackLibrary.Read(store, null).Count));

                foreach (var view in session.Viewpoints.All())
                    _scenes.Add(new KitScene(view.Id, view.Name, view.Folder, view.HasOverrides,
                                             StackLibrary.Read(store, view.Id).Count));

                _onViewpoint = session.Viewpoints.OnViewpoint;
                ReloadLayers(session);
            }

            /// <summary>The selected viewpoint's layers only, without listing the viewpoints again.</summary>
            private void ReloadLayers(Session session)
            {
                _layers.Clear();
                _layers.AddRange(StackLibrary.Read(Section(session), _at));

                _picked.RemoveWhere(id => _layers.All(l => l.Id != id));
            }

            private void Save(Session session)
            {
                StackLibrary.Write(Section(session), _at, _layers);
                session.Store.Save();

                var scene = _scenes.FindIndex(s => s.Id == _at);
                if (scene >= 0)
                {
                    var was = _scenes[scene];
                    _scenes[scene] = new KitScene(was.Id, was.Name, was.Folder, was.HasOverrides, _layers.Count);
                }
            }

            private string SceneName() =>
                _scenes.FirstOrDefault(s => s.Id == _at)?.Name ?? "Default 3D view";

            private string NewId(string stem, int index) =>
                stem + "-" + (_session?.NowTicks ?? 0).ToString(CultureInfo.InvariantCulture)
                + "-" + index.ToString(CultureInfo.InvariantCulture);

            /// <summary>Carry a line to the main page, which draws it when it next opens.</summary>
            private void Carry(UIElement line) => _carried = line;

            // ---------------------------------------------------------------------------------
            // Following the viewpoint Navisworks is on
            // ---------------------------------------------------------------------------------

            internal static string ReadFollow(Session session)
            {
                var saved = Section(session)[FollowKey].AsString();
                return saved != null && Array.IndexOf(Follows, saved) >= 0 ? saved : Follows[0];
            }

            /// <summary>Set from the Settings tab.</summary>
            internal static void SetFollow(Session session, string chosen)
            {
                Section(session).Set(FollowKey, JsonValue.String(chosen));
                session.Store.Save();
            }

            internal static IReadOnlyList<string> FollowChoices => Follows;

            internal static string Follow(Session session) => ReadFollow(session);

            /// <summary>
            /// Listen for viewpoint changes. The setting is read when one arrives rather than here,
            /// because it is changed on the Settings tab while this one stays open.
            /// </summary>
            private void Watch(Session session)
            {
                // It may arrive on any thread and while the host is mid-operation, so the work is
                // done on this screen's thread once the host has finished with it.
                session.Viewpoints.WatchViewpoint(id =>
                    _dispatcher?.BeginInvoke(new Action(() => Went(session, id)),
                                             DispatcherPriority.ApplicationIdle));
            }

            private void Went(Session session, string? id)
            {
                // Null is "do nothing", and so is a page other than the main one: moving the
                // viewpoint under an open editor would save the layer into a different viewpoint.
                _follow = ReadFollow(session);

                if (_follow == Follows[2]) return;
                if (id == null || !_onMain || id == _at) return;
                if (_scenes.All(s => s.Id != id))
                {
                    // A viewpoint this list has not seen: saved since the tab opened.
                    Reload(session);
                    if (_scenes.All(s => s.Id != id)) return;
                    _at = id;
                    _picked.Clear();
                    ReloadLayers(session);
                    ShowMain();
                }
                else
                {
                    Select(session, id);
                }

                if (_follow == Follows[1] && _layers.Count > 0) Apply(session);
            }

            // ---------------------------------------------------------------------------------
            // Apply, explain, export, import
            // ---------------------------------------------------------------------------------

            private void Remember(AppearanceFold fold)
            {
                foreach (var report in fold.Layers) _covers[report.Layer.Id] = report.Covers;
            }

            private void Apply(Session session)
            {
                if (_layers.Count == 0)
                {
                    _said.Children.Clear();
                    _said.Children.Add(Ui.Note("There are no layers in " + SceneName() + " to apply."));
                    return;
                }

                var layers = _layers.ToList();
                var name = SceneName();

                Ui.Run(_said, job => Held(session, layers, job, () =>
                {
                    job.Say("Working out what the layers cover...");

                    var fold = AppearanceStack.Fold(layers, new HostResolver(session));
                    Remember(fold);

                    if (job.IsCancelled) return;

                    var current = session.View.ReadAppearance(fold.Elements.Select(e => e.Key).ToList());
                    var plan = AppearancePlanner.Plan(fold, current);

                    if (plan.IsEmpty)
                    {
                        _said.Children.Add(Ui.Note("The model already looks the way these layers say it should."));
                        return;
                    }

                    if (plan.Clear.Count > 0) session.View.ClearOverrides(plan.Clear);
                    if (plan.Hide.Count > 0) session.View.SetVisible(plan.Hide, false);
                    if (plan.Show.Count > 0) session.View.SetVisible(plan.Show, true);

                    // What Navisworks was actually handed, against what the plan named. A layer that
                    // reports its elements and then changes nothing on screen is told apart here:
                    // either the elements were not found, or they were and the host ignored them.
                    var asked = 0;
                    var handed = 0;

                    foreach (var batch in plan.Colours)
                    {
                        asked += batch.Keys.Count;
                        handed += session.Model.ItemsFor(batch.Keys).Count;
                        session.View.SetColour(batch.Keys, batch.Colour);
                    }

                    foreach (var batch in plan.Transparencies)
                    {
                        asked += batch.Keys.Count;
                        handed += session.Model.ItemsFor(batch.Keys).Count;
                        session.View.SetTransparency(batch.Keys, batch.Transparency);
                    }

                    // Read back what was just written, from a sample: a write Navisworks took but did
                    // not show is told apart from one it ignored or that something undid.
                    var sample = plan.Colours.SelectMany(b => b.Keys.Take(25).Select(k => (Key: k, b.Colour)))
                                     .Take(100).ToList();
                    var showing = 0;

                    if (sample.Count > 0)
                    {
                        var back = session.View.ReadAppearance(sample.Select(x => x.Key).ToList())
                                          .ToDictionary(x => x.Key, x => x.Colour);

                        foreach (var x in sample)
                            if (back.TryGetValue(x.Key, out var now) && now == x.Colour) showing++;
                    }

                    // Applying writes to the document, so the live scene is no longer the one
                    // that was read, whichever viewpoint's layers went on.
                    _cache.Forget(SceneCache.LiveScene);

                    _said.Children.Add(Ui.Done(plan.Explain()));

                    if (handed < asked)
                    {
                        var n = CultureInfo.InvariantCulture;
                        _said.Children.Add(Ui.Note(
                            "Navisworks found " + handed.ToString("N0", n) + " of the " + asked.ToString("N0", n)
                            + " elements given a colour or transparency; the rest were not changed."));
                    }
                    else if (asked > 0)
                    {
                        _said.Children.Add(Ui.Info(
                            "Navisworks was given " + asked.ToString("N0", CultureInfo.InvariantCulture)
                            + " elements to colour or make transparent, and found all of them."));
                    }

                    if (sample.Count > 0 && showing < sample.Count)
                    {
                        var n = CultureInfo.InvariantCulture;
                        _said.Children.Add(Ui.Note(
                            "Read back after the write, " + showing.ToString(n) + " of " + sample.Count.ToString(n)
                            + " sampled elements carry the new colour."));
                    }

                    session.Record(ActivityKind.Appearance,
                                   "applied " + Ui.Count(layers.Count, "layer") + " on " + name);
                }));

                RedrawRows(session);
                RedrawBar(session);
            }

            /// <summary>
            /// Run work on the layers' elements without indexing the federation.
            ///
            /// A layer holds its elements: the keys, and the host's own references to them where it
            /// gave them. The references are found again natively first, so the keys resolve with
            /// no lookup, and the work runs in a scope where nothing indexes. An element that
            /// cannot be found that way is skipped rather than paid for with a walk of the model.
            /// </summary>
            private static void Held(Session session, List<AppearanceLayer> layers, Job job, Action work)
            {
                using (session.Model.WithoutIndex())
                {
                    var refs = layers.Where(l => l.IsEnabled).SelectMany(l => l.Target.Refs).ToList();

                    if (refs.Count > 0)
                    {
                        job.Say("Finding the layers' elements...");
                        session.Model.Recall(refs, seen => job.Step(seen, refs.Count, "elements found"));
                    }

                    work();
                }
            }

            private void Explain(Session session)
            {
                if (_layers.Count == 0)
                {
                    _said.Children.Clear();
                    _said.Children.Add(Ui.Note("There are no layers in " + SceneName() + " to explain."));
                    return;
                }

                var layers = _layers.ToList();

                Ui.Run(_said, job => Held(session, layers, job, () =>
                {
                    job.Say("Working out what the layers cover...");

                    var fold = AppearanceStack.Fold(layers, new HostResolver(session));
                    Remember(fold);

                    var selected = session.Model.SelectedKeys();

                    if (selected.Count == 0)
                    {
                        _said.Children.Add(Ui.Note(fold.ToString()));
                        _said.Children.Add(Ui.Note("Select an element in the model to see which layer "
                                                   + "decides how it looks."));
                        return;
                    }

                    var appearance = fold.For(selected[0]);

                    _said.Children.Add(Ui.Note(appearance == null
                        ? "No layer in " + SceneName() + " covers the selected element."
                        : appearance.Explain()));
                }));

                RedrawRows(session);
                RedrawBar(session);
            }

            private void Export(Session session)
            {
                _said.Children.Clear();

                if (_layers.Count == 0)
                {
                    _said.Children.Add(Ui.Note("There are no layers in " + SceneName() + " to export."));
                    return;
                }

                var file = string.Concat(SceneName().Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c));
                var path = Ui.AskToSave("Export the layers", "Layers|*.json", file + " layers.json");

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

            /// <summary>
            /// Read a file of layers, or another model's saved scheme, into this viewpoint.
            ///
            /// One button for both, told apart by the file: a scheme is an object the snapshot
            /// reader accepts, and a file of layers is not.
            /// </summary>
            private void Import(Session session)
            {
                _said.Children.Clear();

                var path = Ui.AskToOpen("Import layers", "Layers or a scheme|*.json");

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

                if (AppearanceSnapshot.Refuses(json) == null)
                {
                    Bring(session, AppearanceSnapshot.FromJson(json));
                    return;
                }

                // Fresh ids: importing the same file twice would otherwise put two layers with one
                // id in one viewpoint.
                var read = StackLibrary.Copy(LayerStackJson.Read(json), session.NowTicks);

                if (read.Count == 0)
                {
                    _said.Children.Add(Ui.Problem("That file holds no layers this build can read."));
                    return;
                }

                _layers.AddRange(read);
                Save(session);

                Carry(Ui.Done("Imported " + Ui.Count(read.Count, "layer") + "."));
                ShowMain();
            }

            /// <summary>
            /// Another model's overrides, found again by path in this one and added as layers.
            ///
            /// Finding them again is a walk of this model, so it runs as a job.
            /// </summary>
            private void Bring(Session session, AppearanceSnapshot snapshot)
            {
                var options = new TransferOptions();
                var made = new List<AppearanceLayer>();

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

                    made.AddRange(AppearanceTransfer.Layers(match, options, NewId("imported", 0),
                                                            snapshot.Note ?? "Imported"));

                    if (made.Count == 0)
                        _said.Children.Add(Ui.Problem("None of that scheme's elements are in this model."));
                });

                if (made.Count == 0) return;

                _layers.AddRange(made);
                Save(session);

                Carry(Ui.Done("Imported " + Ui.Count(made.Count, "layer") + " from another model's scheme."));
                ShowMain();
            }

            // =================================================================================
            // The main page: viewpoints on the left, the selected viewpoint's layers on the right, and the bar that applies them.
            // =================================================================================

            private StackPanel? _rows;
            private Border? _bar;
            private BoardList? _viewList;

            /// <summary>The width of the viewpoint list, as last dragged.</summary>
            private double _viewsWidth = 320;

            /// <summary>Viewpoint folders folded shut in the list.</summary>
            private readonly HashSet<string> _foldedViews = new HashSet<string>(StringComparer.Ordinal);
            private Border? _layersHost;
            private string _viewNeedle = string.Empty;

            /// <summary>The viewpoint Navisworks is on, read once per reload rather than per row.</summary>
            private string? _onViewpoint;
            private Panel? _prompt;
            private TextBlock? _headLabel;
            private Border? _headPill;
            private Button? _up;
            private Button? _down;
            private Button? _group;
            private Button? _edit;
            private Button? _delete;

            private void ShowMain()
            {
                if (_session == null) return;
                Show(MainPage(_session), main: true);
            }

            private UIElement MainPage(Session session)
            {
                _said = new StackPanel();

                if (_carried != null)
                {
                    _said.Children.Add(Ui.Loose(_carried));
                    _carried = null;
                }

                var root = KitLook.Rows(KitLook.Auto, KitLook.Fill, KitLook.Auto);
                root.Margin = new Thickness(16);

                // The two lists share the width, and the gap between them can be dragged. The width
                // is kept across redraws of the page.
                var cards = KitLook.Columns(KitLook.Px(_viewsWidth), KitLook.Px(12), KitLook.Fill);
                cards.ColumnDefinitions[0].MinWidth = 220;
                cards.ColumnDefinitions[2].MinWidth = 360;
                cards.Children.Add(KitLook.At(ViewpointsCard(session), 0, 0));

                var split = new GridSplitter
                {
                    Width = 12,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Stretch,
                    ResizeDirection = GridResizeDirection.Columns,
                    ResizeBehavior = GridResizeBehavior.PreviousAndNext,
                    Background = Brushes.Transparent,
                    Focusable = false,
                };
                split.DragCompleted += (_, __) => _viewsWidth = cards.ColumnDefinitions[0].ActualWidth;
                cards.Children.Add(KitLook.At(split, 0, 1));
                _layersHost = new Border { Child = LayersCard(session) };
                cards.Children.Add(KitLook.At(_layersHost, 0, 2));
                root.Children.Add(KitLook.At(cards, 1));

                _bar = new Border { Margin = new Thickness(0, 12, 0, 0) }.Wearing("CardStyle");
                _bar.Padding = new Thickness(12, 10, 12, 10);
                RedrawBar(session);
                root.Children.Add(KitLook.At(_bar, 2));

                return root;
            }

            // ---------------------------------------------------------------------------------
            // Viewpoints
            // ---------------------------------------------------------------------------------

            private UIElement ViewpointsCard(Session session)
            {
                // Only the rows on screen are built, and a click redraws the two rows it changes.
                // Building all of them on every click was most of the delay in this tab.
                _viewList = new BoardList(item => ViewItem(session, item));

                var filter = Ui.Find("Filter viewpoints", needle =>
                {
                    _viewNeedle = (needle ?? string.Empty).Trim();
                    FillViews();
                }, 280);
                filter.HorizontalAlignment = HorizontalAlignment.Stretch;
                filter.Text = _viewNeedle;

                FillViews();

                var grid = KitLook.Rows(KitLook.Auto, KitLook.Auto, KitLook.Fill, KitLook.Auto);

                grid.Children.Add(KitLook.At(KitLook.Head(
                    KitLook.Across(KitLook.Caps("Viewpoints"),
                                   KitLook.Pill(_scenes.Count.ToString(CultureInfo.InvariantCulture))),
                    null), 0));

                grid.Children.Add(KitLook.At(KitLook.Band(filter), 1));
                grid.Children.Add(KitLook.At(_viewList, 2));

                grid.Children.Add(KitLook.At(KitLook.Band(KitLook.Hint(
                    "The number is how many layers that viewpoint has. Layers are saved in the "
                    + "project file."), ruledAbove: true), 3));

                return KitLook.Card(grid);
            }

            /// <summary>A folder heading in the viewpoint list.</summary>
            private sealed class KitHeading
            {
                internal KitHeading(string name, int count = 0)
                {
                    Name = name;
                    Count = count;
                }

                internal string Name { get; }

                internal int Count { get; }
            }

            private void FillViews()
            {
                if (_viewList == null) return;

                var wanted = _viewNeedle;

                var shown = _scenes.Where(s => wanted.Length == 0
                                               || s.Name.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0
                                               || (s.Folder ?? string.Empty).IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0)
                                   .ToList();

                var items = new List<object>();

                if (shown.Count == 0) items.Add(new KitHeading(string.Empty));

                // Grouped under their folder, in the order the host lists them. A folded folder
                // keeps its heading and hides its viewpoints; a filter opens every folder, so a
                // match is never hidden inside a shut one.
                foreach (var folder in shown.GroupBy(s => s.Folder ?? string.Empty))
                {
                    if (folder.Key.Length > 0) items.Add(new KitHeading(folder.Key, folder.Count()));

                    if (folder.Key.Length == 0 || wanted.Length > 0 || !_foldedViews.Contains(folder.Key))
                        items.AddRange(folder);
                }

                _viewList.ItemsSource = items;
            }

            private UIElement? ViewItem(Session session, object item)
            {
                if (item is KitHeading heading)
                {
                    if (heading.Name.Length == 0)
                    {
                        var none = KitLook.Hint("No viewpoint matches that.");
                        none.Margin = new Thickness(12);
                        return none;
                    }

                    var shut = _foldedViews.Contains(heading.Name) && _viewNeedle.Length == 0;

                    var caps = KitLook.Caps(heading.Name);
                    caps.TextTrimming = TextTrimming.CharacterEllipsis;

                    var count = KitLook.Mono(heading.Count.ToString(CultureInfo.InvariantCulture));
                    count.VerticalAlignment = VerticalAlignment.Center;

                    var line = KitLook.Columns(KitLook.Px(18), KitLook.Fill, KitLook.Auto);
                    line.Children.Add(KitLook.At(Ui.Glyph(shut ? Glyphs.Right : Glyphs.Down, 12, "Muted"), 0, 0));
                    line.Children.Add(KitLook.At(caps, 0, 1));
                    line.Children.Add(KitLook.At(count, 0, 2));

                    var fold = new Button
                    {
                        Content = line,
                        HorizontalContentAlignment = HorizontalAlignment.Stretch,
                        Padding = new Thickness(8, 8, 12, 4),
                    }.Wearing("ListRow");

                    AutomationProperties.SetName(fold, (shut ? "Open " : "Fold ") + heading.Name);

                    fold.Click += (_, __) =>
                    {
                        if (!_foldedViews.Remove(heading.Name)) _foldedViews.Add(heading.Name);
                        FillViews();
                    };

                    return fold;
                }

                return item is KitScene scene ? ViewRow(session, scene) : null;
            }

            private UIElement ViewRow(Session session, KitScene scene)
            {
                var note = scene.Id == null
                    ? "default view"
                    : scene.Id == _onViewpoint ? "open in Navisworks" : "saved viewpoint";

                var grid = KitLook.Columns(KitLook.Fill, KitLook.Px(34));
                grid.Children.Add(KitLook.At(Ui.Stack(KitLook.Body(scene.Name), KitLook.Mono(note)), 0, 0));

                var count = KitLook.Mono(scene.Layers == 0 ? string.Empty
                                                           : scene.Layers.ToString(CultureInfo.InvariantCulture));
                count.HorizontalAlignment = HorizontalAlignment.Right;
                count.VerticalAlignment = VerticalAlignment.Center;
                grid.Children.Add(KitLook.At(count, 0, 1));

                var button = new Button
                {
                    Content = grid,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                }.Wearing("ListRow");

                // Indented under its folder heading, as on the board.
                button.Padding = new Thickness(string.IsNullOrEmpty(scene.Folder) ? 12 : 24, 6, 12, 6);
                AutomationProperties.SetName(button, scene.Name);

                // A click shows the viewpoint's layers and leaves Navisworks where it is. Going to
                // the viewpoint is the symbol that appears on hover, beside the row.
                button.Click += (_, __) => Select(session, scene.Id);

                var row = KitLook.Columns(KitLook.Fill, KitLook.Auto);
                row.Children.Add(KitLook.At(button, 0, 0));

                Button? go = null;

                if (scene.Id != null)
                {
                    var id = scene.Id;

                    go = Ui.Icon(Glyphs.Onward, "Go to " + scene.Name + " in Navisworks", () =>
                    {
                        if (!session.Viewpoints.Apply(id))
                        {
                            _said.Children.Clear();
                            _said.Children.Add(Ui.Problem(session.Viewpoints.LastProblem
                                                          ?? "Navisworks would not go to that viewpoint."));
                            return;
                        }

                        _onViewpoint = id;
                        Select(session, id);
                    });

                    go.Visibility = Visibility.Hidden;
                    go.VerticalAlignment = VerticalAlignment.Center;
                    go.Margin = new Thickness(0, 0, 6, 0);
                    row.Children.Add(KitLook.At(go, 0, 1));
                }

                var frame = new Border
                {
                    Child = row,
                    BorderThickness = new Thickness(3, 0, 0, 0),
                    Background = Brushes.Transparent,
                };

                if (go != null)
                {
                    frame.MouseEnter += (_, __) => go.Visibility = Visibility.Visible;
                    frame.MouseLeave += (_, __) => go.Visibility = Visibility.Hidden;
                }

                if (scene.Id == _at)
                {
                    frame.Tint(Border.BackgroundProperty, "AccentWash");
                    frame.Tint(Border.BorderBrushProperty, "Accent");
                }

                return frame;
            }

            /// <summary>
            /// Show another viewpoint's layers.
            ///
            /// Only what changes is redrawn: the two rows whose highlight moves, the layers card
            /// and the bar. The viewpoint list is not read from the host again.
            /// </summary>
            private void Select(Session session, string? id)
            {
                if (id == _at) return;

                var was = _at;
                _at = id;
                _picked.Clear();
                ReloadLayers(session);

                if (_viewList != null && _layersHost != null && _onMain)
                {
                    foreach (var item in _viewList.Items)
                        if (item is KitScene scene && (scene.Id == was || scene.Id == id)) _viewList.Redraw(scene);

                    _said = new StackPanel();
                    _layersHost.Child = LayersCard(session);
                    RedrawBar(session);
                    return;
                }

                ShowMain();
            }


            // ---------------------------------------------------------------------------------
            // Layers
            // ---------------------------------------------------------------------------------

            private UIElement LayersCard(Session session)
            {
                _headLabel = KitLook.Caps(string.Empty);
                _headPill = KitLook.Pill(string.Empty);

                _up = Ui.Icon(Glyphs.Up, "Move up", () => Move(session, -1));
                _down = Ui.Icon(Glyphs.Down, "Move down", () => Move(session, 1));
                _group = Ui.Icon(Glyphs.Group, "Put the selected layers in a group", () => AskGroup(session));
                _edit = Ui.Icon(Glyphs.Pencil, "Edit layer", () => EditPicked(session));
                _delete = Ui.Icon(Glyphs.Bin, "Delete the selected layers", () => DeletePicked(session), "RedTx");

                var verbs = KitLook.Across(_up, _down, _group, _edit, _delete);
                foreach (FrameworkElement verb in verbs.Children) verb.Margin = new Thickness(2, 0, 0, 0);

                var actions = new WrapPanel();
                foreach (var action in new UIElement[]
                {
                    KitLook.Glyphed(Ui.Primary("Add layer", () => ShowEditor(session, null)), Glyphs.Add, onAccent: true),
                    KitLook.Glyphed(Ui.Button("Scan this viewpoint", () => ShowScan(session)), Glyphs.Rescan),
                    KitLook.Glyphed(Ui.Button("Copy from another viewpoint", () => ShowCopy(session)), Glyphs.Copy),
                    KitLook.Glyphed(Ui.Button("Import", () => Import(session)), Glyphs.Import),
                })
                {
                    if (action is FrameworkElement element) element.Margin = new Thickness(0, 0, 6, 0);
                    actions.Children.Add(action);
                }

                _prompt = new StackPanel();
                _rows = new StackPanel();

                var body = new StackPanel();

                if (_layers.Count == 0)
                {
                    body.Children.Add(Empty());
                }
                else
                {
                    body.Children.Add(Header());
                    body.Children.Add(Ui.Loose(_rows));
                }

                var grid = KitLook.Rows(KitLook.Auto, KitLook.Auto, KitLook.Auto, KitLook.Auto,
                                        KitLook.Auto, KitLook.Fill, KitLook.Auto);

                grid.Children.Add(KitLook.At(KitLook.Head(KitLook.Across(_headLabel, _headPill), verbs), 0));
                grid.Children.Add(KitLook.At(KitLook.Band(actions), 1));
                grid.Children.Add(KitLook.At(_prompt, 2));

                var said = new Border { Child = _said, Padding = new Thickness(12, 0, 12, 0) };
                grid.Children.Add(KitLook.At(said, 3));

                var notice = Notice(session);
                if (notice != null) grid.Children.Add(KitLook.At(notice, 4));

                grid.Children.Add(KitLook.At(new ScrollViewer
                {
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Content = body,
                }, 5));

                grid.Children.Add(KitLook.At(KitLook.Band(KitLook.Hint(
                    "Later layers take precedence. Groups do not affect order."), ruledAbove: true), 6));

                RedrawRows(session);

                return KitLook.Card(grid);
            }

            private static UIElement Empty()
            {
                var what = KitLook.Body("No layers in this viewpoint yet.");
                what.HorizontalAlignment = HorizontalAlignment.Center;

                var how = KitLook.Hint("Add one by hand, scan the viewpoint for overrides that are "
                                       + "already in the model, copy from another viewpoint, or "
                                       + "import a file.");
                how.TextAlignment = TextAlignment.Center;
                how.MaxWidth = 420;
                how.Margin = new Thickness(0, 4, 0, 0);

                var stack = Ui.Stack(what, how);
                stack.Margin = new Thickness(24, 32, 24, 32);
                stack.HorizontalAlignment = HorizontalAlignment.Center;
                return stack;
            }

            /// <summary>
            /// The line that says a viewpoint holds overrides no layer accounts for.
            ///
            /// Only said when it is known for nothing: a saved viewpoint reports whether it carries
            /// overrides of its own, and a scan of the live scene may already be kept. Shown when
            /// the viewpoint has no layers, because with none every override is unaccounted for.
            /// </summary>
            private Border? Notice(Session session)
            {
                if (_layers.Count > 0) return null;

                string? line = null;
                var scene = _scenes.FirstOrDefault(s => s.Id == _at);

                if (scene != null && scene.Id != null && scene.HasOverrides)
                {
                    line = "This viewpoint carries overrides that no layer here accounts for.";
                }
                else if (_at == null)
                {
                    var kept = _cache.Get(SceneCache.LiveScene, session.Model.Generation);
                    if (kept != null && kept.Report.Origins.Count > 0)
                        line = Ui.Count(kept.Report.Origins.Count, "place") + " in the model carry overrides "
                               + "that no layer here accounts for.";
                }

                if (line == null) return null;

                var text = new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                text.Tint(TextBlock.ForegroundProperty, "AmberTx");

                var scan = new Button { Content = "Scan to see them" }.Wearing("LinkBtn");
                scan.Margin = new Thickness(10, 0, 0, 0);
                scan.Click += (_, __) => ShowScan(session);

                var dock = new DockPanel { LastChildFill = true };
                DockPanel.SetDock(scan, Dock.Right);
                dock.Children.Add(scan);
                dock.Children.Add(text);

                var band = new Border
                {
                    Child = dock,
                    Padding = new Thickness(12, 8, 12, 8),
                    BorderThickness = new Thickness(0, 0, 0, 1),
                };

                band.Tint(Border.BackgroundProperty, "AmberBg");
                band.Tint(Border.BorderBrushProperty, "AmberBd");
                return band;
            }

            /// <summary>The shared column widths of a layer row and its header.</summary>
            private static Grid RowGrid() =>
                KitLook.Columns(KitLook.Px(24), KitLook.Px(30), KitLook.Px(24), KitLook.Fill,
                                KitLook.Px(72), KitLook.Px(170));

            private static UIElement Header()
            {
                var grid = RowGrid();
                grid.Margin = new Thickness(12, 8, 12, 6);

                grid.Children.Add(KitLook.At(KitLook.Caps("Layer"), 0, 3));

                var covers = KitLook.Caps("Covers");
                covers.HorizontalAlignment = HorizontalAlignment.Right;
                covers.Margin = new Thickness(0, 0, 10, 0);
                grid.Children.Add(KitLook.At(covers, 0, 4));

                grid.Children.Add(KitLook.At(KitLook.Caps("Rule"), 0, 5));
                return grid;
            }

            private void RedrawRows(Session session)
            {
                RefreshHead();

                if (_rows == null) return;

                _rows.Children.Clear();

                // Runs of the same group, in list order. A group occurring twice is drawn twice:
                // gathering it would show an order the list does not have, and the order is what
                // decides which layer wins.
                var runs = new List<KeyValuePair<string?, List<AppearanceLayer>>>();

                foreach (var layer in _layers)
                {
                    if (runs.Count > 0 && runs[runs.Count - 1].Key == layer.Group)
                        runs[runs.Count - 1].Value.Add(layer);
                    else
                        runs.Add(new KeyValuePair<string?, List<AppearanceLayer>>(
                            layer.Group, new List<AppearanceLayer> { layer }));
                }

                for (var i = 0; i < runs.Count; i++)
                {
                    var name = runs[i].Key;
                    var members = runs[i].Value;
                    var key = (name ?? string.Empty) + "#" + i.ToString(CultureInfo.InvariantCulture);

                    if (name != null) _rows.Children.Add(GroupRow(session, name, members, key));

                    if (name == null || !_shut.Contains(key))
                        foreach (var layer in members) _rows.Children.Add(LayerRow(session, layer));
                }
            }

            private UIElement GroupRow(Session session, string name, List<AppearanceLayer> members, string key)
            {
                var open = !_shut.Contains(key);
                var allOn = members.All(l => l.IsEnabled);

                var grid = RowGrid();

                grid.Children.Add(KitLook.At(Ui.Icon(open ? Glyphs.Down : Glyphs.Right,
                    (open ? "Collapse " : "Expand ") + name, () =>
                    {
                        if (!_shut.Remove(key)) _shut.Add(key);
                        RedrawRows(session);
                    }), 0, 0));

                grid.Children.Add(KitLook.At(Ui.Icon(allOn ? Glyphs.Eye : Glyphs.EyeOff,
                    (allOn ? "Turn off everything in " : "Turn on everything in ") + name, () =>
                    {
                        foreach (var layer in members) layer.IsEnabled = !allOn;
                        Save(session);
                        RedrawRows(session);
                        RedrawBar(session);
                    }), 0, 1));

                var label = KitLook.Caps(name);
                label.VerticalAlignment = VerticalAlignment.Center;
                grid.Children.Add(KitLook.At(label, 0, 3));

                var count = KitLook.Mono(members.Count.ToString(CultureInfo.InvariantCulture));
                count.HorizontalAlignment = HorizontalAlignment.Right;
                count.VerticalAlignment = VerticalAlignment.Center;
                count.Margin = new Thickness(0, 0, 10, 0);
                grid.Children.Add(KitLook.At(count, 0, 4));

                var band = new Border
                {
                    Child = grid,
                    Padding = new Thickness(12, 3, 12, 3),
                    BorderThickness = new Thickness(0, 1, 0, 0),
                };

                band.Tint(Border.BackgroundProperty, "Card2");
                band.Tint(Border.BorderBrushProperty, "Bd");
                return band;
            }

            private UIElement LayerRow(Session session, AppearanceLayer layer)
            {
                var grid = RowGrid();

                var tick = new CheckBox
                {
                    IsChecked = _picked.Contains(layer.Id),
                    VerticalAlignment = VerticalAlignment.Center,
                };

                AutomationProperties.SetName(tick, "Select " + layer.Name);

                tick.Checked += (_, __) =>
                {
                    _picked.Add(layer.Id);
                    RedrawRows(session);
                };

                tick.Unchecked += (_, __) =>
                {
                    _picked.Remove(layer.Id);
                    RedrawRows(session);
                };

                grid.Children.Add(KitLook.At(tick, 0, 0));

                grid.Children.Add(KitLook.At(Ui.Icon(layer.IsEnabled ? Glyphs.Eye : Glyphs.EyeOff,
                    (layer.IsEnabled ? "Turn off " : "Turn on ") + layer.Name, () =>
                    {
                        layer.IsEnabled = !layer.IsEnabled;
                        Save(session);
                        RedrawRows(session);
                        RedrawBar(session);
                    }), 0, 1));

                grid.Children.Add(KitLook.At(KitLook.Swatch(layer.Colour, layer.Visible == false), 0, 2));

                var text = Ui.Stack(KitLook.Body(layer.Name), KitLook.Mono(layer.Target.Description));
                text.VerticalAlignment = VerticalAlignment.Center;
                grid.Children.Add(KitLook.At(text, 0, 3));

                var covers = KitLook.Mono(Covers(layer));
                covers.HorizontalAlignment = HorizontalAlignment.Right;
                covers.VerticalAlignment = VerticalAlignment.Center;
                covers.Margin = new Thickness(0, 0, 10, 0);
                grid.Children.Add(KitLook.At(covers, 0, 4));

                var rule = KitLook.Hint(Rule(layer));
                rule.VerticalAlignment = VerticalAlignment.Center;
                if (!layer.IsEnabled) rule.TextDecorations = TextDecorations.Strikethrough;
                grid.Children.Add(KitLook.At(rule, 0, 5));

                var band = new Border
                {
                    Child = grid,
                    Padding = new Thickness(12, 5, 12, 5),
                    BorderThickness = new Thickness(0, 1, 0, 0),
                };

                band.Tint(Border.BorderBrushProperty, "Bd");
                if (_picked.Contains(layer.Id)) band.Tint(Border.BackgroundProperty, "AccentWash");
                else band.Background = Brushes.Transparent;

                // The whole row picks the layer, not only its box; a double click opens it. Clicks
                // on the row's own controls - the box, the eye - are theirs.
                band.Cursor = System.Windows.Input.Cursors.Hand;

                band.MouseLeftButtonUp += (_, e) =>
                {
                    if (OnControl(e.OriginalSource as DependencyObject, band)) return;

                    if (!_picked.Remove(layer.Id)) _picked.Add(layer.Id);
                    RedrawRows(session);
                };

                band.MouseLeftButtonDown += (_, e) =>
                {
                    if (e.ClickCount != 2 || OnControl(e.OriginalSource as DependencyObject, band)) return;

                    e.Handled = true;
                    ShowEditor(session, layer);
                };

                return band;
            }

            /// <summary>Whether a click landed on a control inside the row rather than the row itself.</summary>
            private static bool OnControl(DependencyObject? from, DependencyObject row)
            {
                for (var at = from; at != null && !ReferenceEquals(at, row); at = Parent(at))
                    if (at is ButtonBase) return true;

                return false;
            }

            private static DependencyObject? Parent(DependencyObject child) =>
                child is Visual || child is System.Windows.Media.Media3D.Visual3D
                    ? VisualTreeHelper.GetParent(child)
                    : LogicalTreeHelper.GetParent(child);

            /// <summary>
            /// How many elements a layer covers, where that is known without a search.
            ///
            /// A list of elements is its own count. A set or a search is counted when the layers are
            /// applied or explained, which runs the searches as a job; until then it shows a dash
            /// rather than running a search on every redraw.
            /// </summary>
            private string Covers(AppearanceLayer layer)
            {
                if (layer.Target.Expression == null)
                    return layer.Target.Keys.Count.ToString("N0", CultureInfo.InvariantCulture);

                return _covers.TryGetValue(layer.Id, out var counted)
                    ? counted.ToString("N0", CultureInfo.InvariantCulture)
                    : "-";
            }

            private static string Rule(AppearanceLayer layer)
            {
                string rule;

                if (layer.Visible == false)
                {
                    rule = "Hidden";
                }
                else
                {
                    // As the board writes it: "Amber, solid", "Red, 40% transparent", "70% transparent".
                    var clear = layer.Transparency == null
                        ? null
                        : ((int)Math.Round(layer.Transparency.Value * 100)).ToString(CultureInfo.InvariantCulture)
                          + "% transparent";

                    if (layer.Colour != null) rule = ColourName(layer.Colour.Value) + ", " + (clear ?? "solid");
                    else rule = clear ?? "Decides nothing";
                }

                return layer.IsEnabled ? rule : rule + " - off";
            }

            private List<AppearanceLayer> Picked() => _layers.Where(l => _picked.Contains(l.Id)).ToList();

            private void RefreshHead()
            {
                var picked = Picked().Count;

                if (_headLabel != null) _headLabel.Text = "Layers in " + SceneName();

                if (_headPill?.Child is TextBlock pill)
                    pill.Text = picked == 0
                        ? Ui.Count(_layers.Count, "layer")
                        : picked.ToString(CultureInfo.InvariantCulture) + " of "
                          + _layers.Count.ToString(CultureInfo.InvariantCulture) + " selected";

                if (_up != null) _up.IsEnabled = picked == 1;
                if (_down != null) _down.IsEnabled = picked == 1;
                if (_group != null) _group.IsEnabled = picked > 0;
                if (_edit != null) _edit.IsEnabled = picked == 1;
                if (_delete != null) _delete.IsEnabled = picked > 0;
            }

            private void Move(Session session, int by)
            {
                var picked = Picked();
                if (picked.Count != 1) return;

                var from = _layers.IndexOf(picked[0]);
                var to = from + by;

                if (from < 0 || to < 0 || to >= _layers.Count) return;

                _layers.RemoveAt(from);
                _layers.Insert(to, picked[0]);

                Save(session);
                RedrawRows(session);
            }

            private void AskGroup(Session session)
            {
                if (_prompt == null) return;

                var picked = Picked();
                if (picked.Count == 0) return;

                var shared = picked.Select(l => l.Group).Distinct().Count() == 1 ? picked[0].Group : null;
                var name = Ui.Text(shared ?? string.Empty, "Group name", null, 220);

                _prompt.Children.Clear();

                var row = KitLook.Across(
                    KitLook.Lbl("Put " + Ui.Count(picked.Count, "layer") + " in the group"),
                    name,
                    Ui.Primary("Group them", () =>
                    {
                        var called = (name.Text ?? string.Empty).Trim();
                        foreach (var layer in picked) layer.Group = called.Length == 0 ? null : called;

                        Save(session);
                        _prompt.Children.Clear();
                        RedrawRows(session);
                    }),
                    Ui.Button("Cancel", () => _prompt.Children.Clear()));

                ((TextBlock)row.Children[0]).VerticalAlignment = VerticalAlignment.Center;

                _prompt.Children.Add(KitLook.Band(row));
            }

            private void EditPicked(Session session)
            {
                var picked = Picked();
                if (picked.Count == 1) ShowEditor(session, picked[0]);
            }

            private void DeletePicked(Session session)
            {
                var picked = Picked();
                if (picked.Count == 0) return;

                foreach (var layer in picked) _layers.Remove(layer);
                _picked.Clear();

                Save(session);

                Carry(Ui.Done("Deleted " + Ui.Count(picked.Count, "layer") + "."));
                ShowMain();
            }

            private void RedrawBar(Session session)
            {
                if (_bar == null) return;

                var known = _layers.Where(l => l.Target.Expression == null || _covers.ContainsKey(l.Id)).ToList();
                var total = known.Sum(l => l.Target.Expression == null
                                               ? l.Target.Keys.Count
                                               : _covers[l.Id]);

                var line = _layers.Count == 0
                    ? "Nothing to apply yet."
                    : Ui.Count(_layers.Count, "layer")
                      + (known.Count == _layers.Count && total > 0
                          ? " over " + total.ToString("N0", CultureInfo.InvariantCulture) + " items"
                          : string.Empty)
                      + ". Nothing is written until applied.";

                var text = KitLook.Hint(line);
                text.VerticalAlignment = VerticalAlignment.Center;
                text.Margin = new Thickness(12, 0, 12, 0);

                var right = KitLook.Across(
                    KitLook.Glyphed(Ui.Button("Explain result", () => Explain(session)), Glyphs.Trend),
                    KitLook.Glyphed(Ui.Button("Export", () => Export(session)), Glyphs.Upload));

                var dock = new DockPanel { LastChildFill = true };
                DockPanel.SetDock(right, Dock.Right);
                dock.Children.Add(right);

                var apply = Ui.Primary("Apply to the model", () => Apply(session));
                DockPanel.SetDock(apply, Dock.Left);
                dock.Children.Add(apply);
                dock.Children.Add(text);

                _bar.Child = dock;
            }

            // =================================================================================
            // <summary>The add or edit page.</summary>
            // =================================================================================

            /// <summary>Coordination colours, offered as one press each.</summary>
            private static readonly string[] Palette =
            {
                "#DC2626", "#F97316", "#F59E0B", "#EAB308", "#16A34A", "#0D9488",
                "#2563EB", "#7C3AED", "#DB2777", "#94A3B8", "#334155",
            };

            /// <summary>What each palette colour is called, in the same order.</summary>
            private static readonly string[] PaletteNames =
            {
                "Red", "Orange", "Amber", "Yellow", "Green", "Teal",
                "Blue", "Violet", "Pink", "Grey", "Slate",
            };

            /// <summary>A palette colour by its name; any other colour by its hex code.</summary>
            private static string ColourName(Colour colour)
            {
                for (var i = 0; i < Palette.Length; i++)
                    if (Colour.TryParse(Palette[i], out var known)
                        && known.R == colour.R && known.G == colour.G && known.B == colour.B)
                        return PaletteNames[i];

                return colour.ToString();
            }

            private void ShowEditor(Session session, AppearanceLayer? editing) =>
                Show(EditorPage(session, editing), main: false);

            private UIElement EditorPage(Session session, AppearanceLayer? editing)
            {
                var said = new StackPanel();

                // ---- name and group --------------------------------------------------------

                var name = Ui.Text(editing?.Name ?? string.Empty, "Ducts amber", null, 240);
                name.HorizontalAlignment = HorizontalAlignment.Stretch;

                var group = new ComboBox { IsEditable = true, Text = editing?.Group ?? string.Empty, MinWidth = 170 };
                foreach (var known in _layers.Select(l => l.Group).Where(g => g != null).Distinct())
                    group.Items.Add(known);

                var naming = KitLook.Columns(KitLook.Fill, KitLook.Px(12), KitLook.Px(190));
                naming.Children.Add(KitLook.At(Ui.Stack(KitLook.Lbl("Name"), name), 0, 0));
                naming.Children.Add(KitLook.At(Ui.Stack(KitLook.Lbl("Group"), group), 0, 2));

                // ---- what it applies to ----------------------------------------------------

                var keep = new RadioButton { GroupName = "kit-target", Content = "What it covers now" };
                var everything = new RadioButton { GroupName = "kit-target", Content = "Everything visible" };
                var selection = new RadioButton { GroupName = "kit-target", Content = "What is selected now" };
                var sets = new RadioButton { GroupName = "kit-target", Content = "Sets" };
                var own = new RadioButton { GroupName = "kit-target", Content = "A search of my own" };

                var selected = session.Model.SelectedKeys().Count;
                var setSummary = KitLook.Mono(string.Empty);

                var picks = ReadSets(said);
                var ticked = new HashSet<string>(StringComparer.Ordinal);
                var setList = new StackPanel();
                var kind = "All";
                var needle = string.Empty;

                void Summarise() =>
                    setSummary.Text = ticked.Count == 0 ? "none ticked" : Ui.Count(ticked.Count, "set");

                void FillSets()
                {
                    setList.Children.Clear();

                    var shown = picks.Where(p => (kind == "All" || p.Kind == kind)
                                                 && (needle.Length == 0
                                                     || p.Trail.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0))
                                     .ToList();

                    if (shown.Count == 0)
                    {
                        var none = KitLook.Hint(picks.Count == 0
                            ? "This model has no selection or search sets."
                            : "No set matches that.");
                        none.Margin = new Thickness(10, 8, 10, 8);
                        setList.Children.Add(none);
                        return;
                    }

                    foreach (var pick in shown)
                    {
                        var box = new CheckBox { IsChecked = ticked.Contains(pick.Trail), VerticalAlignment = VerticalAlignment.Center };
                        AutomationProperties.SetName(box, "Use " + pick.Name);

                        box.Checked += (_, __) =>
                        {
                            ticked.Add(pick.Trail);
                            sets.IsChecked = true;
                            Summarise();
                        };

                        box.Unchecked += (_, __) =>
                        {
                            ticked.Remove(pick.Trail);
                            Summarise();
                        };

                        var row = KitLook.Columns(KitLook.Px(24), KitLook.Fill, KitLook.Px(84), KitLook.Px(70));
                        row.Children.Add(KitLook.At(box, 0, 0));
                        row.Children.Add(KitLook.At(Ui.Stack(KitLook.Mono(pick.Name),
                                                             pick.Folder.Length == 0 ? null : KitLook.Hint(pick.Folder)), 0, 1));
                        row.Children.Add(KitLook.At(Badge(pick.Kind), 0, 2));

                        var items = KitLook.Mono(pick.Items);
                        items.HorizontalAlignment = HorizontalAlignment.Right;
                        items.VerticalAlignment = VerticalAlignment.Center;
                        row.Children.Add(KitLook.At(items, 0, 3));

                        var band = new Border
                        {
                            Child = row,
                            Padding = new Thickness(10, 4, 10, 4),
                            BorderThickness = new Thickness(0, 1, 0, 0),
                        };

                        band.Tint(Border.BorderBrushProperty, "Bd");
                        setList.Children.Add(band);
                    }
                }

                var find = Ui.Find("Find a set", typed =>
                {
                    needle = (typed ?? string.Empty).Trim();
                    FillSets();
                }, 220);

                var chips = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0) };
                var chipButtons = new List<ToggleButton>();

                foreach (var option in new[] { "All", "Selection", "Search" })
                {
                    var chip = new ToggleButton { Content = option, IsChecked = option == kind }.Wearing("Segment");
                    chip.Click += (_, __) =>
                    {
                        kind = option;
                        foreach (var other in chipButtons) other.IsChecked = ReferenceEquals(other, chip);
                        FillSets();
                    };

                    chipButtons.Add(chip);
                    chips.Children.Add(chip);
                }

                var setTools = new DockPanel { LastChildFill = true };
                DockPanel.SetDock(chips, Dock.Right);
                setTools.Children.Add(chips);
                setTools.Children.Add(find);

                var setFrame = new Border
                {
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Margin = new Thickness(0, 8, 0, 0),
                    Child = new ScrollViewer
                    {
                        MaxHeight = 190,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                        Content = setList,
                    },
                };

                setFrame.Tint(Border.BorderBrushProperty, "Bd");

                var setHelp = KitLook.Hint("Tick more than one to cover them all. A search set re-runs on "
                                           + "every apply; a selection set is a fixed list.");
                setHelp.Margin = new Thickness(0, 6, 0, 0);

                var setBlock = Ui.Stack(setTools, setFrame, setHelp);
                setBlock.Margin = new Thickness(26, 6, 0, 0);

                // A search of my own: which property, how it compares, and to what.
                var tab = Ui.Text(string.Empty, "Element", null, 110);
                var property = Ui.Text(string.Empty, "Category", null, 120);
                var compare = Ui.Choice(new[] { "is", "contains" }, "is", null, 90);
                var value = Ui.Text(string.Empty, "Ducts", null, 140);

                foreach (var field in new TextBox[] { tab, property, value })
                    field.TextChanged += (_, __) => own.IsChecked = true;

                var search = KitLook.Across(tab, property, compare, value);
                search.Margin = new Thickness(26, 6, 0, 0);

                var searchHelp = KitLook.Hint("Property tab, property name, then the value to match. "
                                              + "Re-run on every apply.");
                searchHelp.Margin = new Thickness(26, 4, 0, 0);

                Prefill(editing, keep, everything, selection, sets, own, picks, ticked, tab, property, compare, value);
                Summarise();
                FillSets();

                var appliesTo = KitLook.Box(
                    KitLook.Caps("Applies to"),
                    editing == null ? null : Option(keep, KitLook.Mono(editing.Target.Description)),
                    Option(everything, null),
                    Option(selection, KitLook.Mono(selected.ToString("N0", CultureInfo.InvariantCulture))),
                    Option(sets, setSummary),
                    setBlock,
                    Option(own, null),
                    search,
                    searchHelp);

                // ---- what it does ----------------------------------------------------------

                var hex = Ui.Text(editing?.Colour?.ToString() ?? string.Empty, "#rrggbb", null, 110);
                var preview = new Border
                {
                    Width = 30,
                    Height = 30,
                    CornerRadius = new CornerRadius(6),
                    BorderThickness = new Thickness(1),
                };

                preview.Tint(Border.BorderBrushProperty, "BdStrong");

                void Paint()
                {
                    if (Colour.TryParse((hex.Text ?? string.Empty).Trim(), out var parsed))
                        preview.Background = new SolidColorBrush(Color.FromRgb(parsed.R, parsed.G, parsed.B));
                    else
                        preview.Tint(Border.BackgroundProperty, "Well");
                }

                hex.TextChanged += (_, __) => Paint();
                Paint();

                var palette = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };

                foreach (var code in Palette)
                {
                    Colour.TryParse(code, out var swatchColour);

                    var swatch = new Button
                    {
                        Width = 22,
                        Height = 22,
                        Margin = new Thickness(0, 0, 6, 6),
                        ToolTip = code,
                        BorderThickness = new Thickness(1),
                        Background = new SolidColorBrush(Color.FromRgb(swatchColour.R, swatchColour.G, swatchColour.B)),
                        Template = SwatchTemplate(),
                    };

                    AutomationProperties.SetName(swatch, "Colour " + code);
                    swatch.Tint(Border.BorderBrushProperty, "BdStrong");
                    swatch.Click += (_, __) => hex.Text = code;
                    palette.Children.Add(swatch);
                }

                var colourRow = KitLook.Across(preview, hex, Ui.Button("Clear", () => hex.Text = string.Empty));
                foreach (FrameworkElement part in colourRow.Children) part.VerticalAlignment = VerticalAlignment.Center;

                var clear = new Slider
                {
                    Minimum = 0,
                    Maximum = 100,
                    TickFrequency = 5,
                    IsSnapToTickEnabled = true,
                    Value = Math.Round((editing?.Transparency ?? 0) * 100),
                    VerticalAlignment = VerticalAlignment.Center,
                };

                AutomationProperties.SetName(clear, "Transparency");

                var clearText = KitLook.Mono(((int)clear.Value).ToString(CultureInfo.InvariantCulture) + "%");
                clearText.VerticalAlignment = VerticalAlignment.Center;
                clearText.Margin = new Thickness(10, 0, 0, 0);
                clear.ValueChanged += (_, __) =>
                    clearText.Text = ((int)clear.Value).ToString(CultureInfo.InvariantCulture) + "%";

                var clearRow = KitLook.Columns(KitLook.Fill, KitLook.Px(52));
                clearRow.Children.Add(KitLook.At(clear, 0, 0));
                clearRow.Children.Add(KitLook.At(clearText, 0, 1));

                var hide = new CheckBox
                {
                    Content = "Hide what this layer covers",
                    IsChecked = editing?.Visible == false,
                };

                var hideHelp = KitLook.Hint("Takes precedence over colour and transparency.");
                hideHelp.Margin = new Thickness(24, 2, 0, 0);

                var does = KitLook.Box(
                    KitLook.Caps("Override"),
                    Field("Colour", Ui.Stack(colourRow, palette)),
                    Field("Transparency", clearRow),
                    Ui.Stack(hide, hideHelp));

                // ---- the page --------------------------------------------------------------

                var save = Ui.Primary("Save", () =>
                {
                    said.Children.Clear();

                    var target = Target(session, editing, keep, everything, selection, sets, own, picks,
                                        ticked, tab, property, compare, value, said);
                    if (target == null) return;

                    var called = (name.Text ?? string.Empty).Trim();

                    if (called.Length == 0)
                    {
                        said.Children.Add(Ui.Problem("Give the layer a name."));
                        return;
                    }

                    var layer = new AppearanceLayer(editing?.Id ?? NewId("layer", _layers.Count), called, target)
                    {
                        IsEnabled = editing?.IsEnabled ?? true,
                        Note = editing?.Note,
                    };

                    var folder = (group.Text ?? string.Empty).Trim();
                    if (folder.Length > 0) layer.Group = folder;

                    var ink = (hex.Text ?? string.Empty).Trim();

                    if (ink.Length > 0)
                    {
                        if (!Colour.TryParse(ink, out var parsed))
                        {
                            said.Children.Add(Ui.Problem("That is not a colour: " + ink));
                            return;
                        }

                        layer.Colour = parsed;
                    }

                    if (clear.Value > 0) layer.Transparency = clear.Value / 100.0;
                    if (hide.IsChecked == true) layer.Visible = false;

                    if (layer.IsEmpty)
                    {
                        said.Children.Add(Ui.Problem("That layer would change nothing. Give it a colour, "
                                                     + "a transparency, or hide what it covers."));
                        return;
                    }

                    var at = editing == null ? -1 : _layers.IndexOf(editing);
                    if (at >= 0) _layers[at] = layer;
                    else _layers.Add(layer);

                    _covers.Remove(layer.Id);
                    Save(session);

                    Carry(Ui.Done((editing == null ? "Added " : "Saved ") + layer.Name + "."));
                    ShowMain();
                });

                var cancel = Ui.Button("Cancel", ShowMain);

                var foot = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 14, 0, 0) };
                foot.Children.Add(save);
                foot.Children.Add(cancel);
                cancel.Margin = new Thickness(8, 0, 0, 0);

                if (editing != null)
                {
                    var delete = new Button { Content = "Delete" }.Wearing("DangerBtn");
                    delete.Click += (_, __) =>
                    {
                        _layers.Remove(editing);
                        _picked.Remove(editing.Id);
                        Save(session);
                        Carry(Ui.Done("Deleted " + editing.Name + "."));
                        ShowMain();
                    };

                    DockPanel.SetDock(delete, Dock.Right);
                    foot.Children.Add(delete);
                }

                var title = KitLook.Title(editing == null ? "Add a layer" : "Edit layer");
                var where = KitLook.Mono(SceneName());
                where.Margin = new Thickness(0, 2, 0, 0);

                var page = Ui.Stack(title, where, naming, appliesTo, does, said, foot);
                naming.Margin = new Thickness(0, 14, 0, 0);
                appliesTo.Margin = new Thickness(0, 14, 0, 0);
                does.Margin = new Thickness(0, 12, 0, 0);
                said.Margin = new Thickness(0, 10, 0, 0);

                return KitLook.Narrow(page);
            }

            private static UIElement Option(RadioButton radio, UIElement? aside)
            {
                var grid = KitLook.Columns(KitLook.Fill, KitLook.Auto);
                grid.Children.Add(KitLook.At(radio, 0, 0));

                if (aside is FrameworkElement element)
                {
                    element.VerticalAlignment = VerticalAlignment.Center;
                    grid.Children.Add(KitLook.At(element, 0, 1));
                }

                return grid;
            }

            private static UIElement Field(string label, UIElement control)
            {
                var grid = KitLook.Columns(KitLook.Px(110), KitLook.Fill);
                var caption = KitLook.Lbl(label);
                caption.VerticalAlignment = VerticalAlignment.Top;
                caption.Margin = new Thickness(0, 6, 0, 0);
                grid.Children.Add(KitLook.At(caption, 0, 0));
                grid.Children.Add(KitLook.At(control, 0, 1));
                return grid;
            }

            private static Border Badge(string text)
            {
                var label = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold };
                label.Tint(TextBlock.ForegroundProperty, "BlueTx");

                var badge = new Border
                {
                    Child = label,
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(7, 0, 7, 1),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                };

                badge.Tint(Border.BackgroundProperty, "BlueBg");
                return badge;
            }

            private static ControlTemplate SwatchTemplate()
            {
                var plate = new FrameworkElementFactory(typeof(Border));
                plate.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
                plate.SetBinding(Border.BackgroundProperty,
                    new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
                plate.SetBinding(Border.BorderBrushProperty,
                    new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
                plate.SetBinding(Border.BorderThicknessProperty,
                    new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });

                return new ControlTemplate(typeof(Button)) { VisualTree = plate };
            }

            /// <summary>
            /// The host's sets, with their kind and size, read once for the page.
            ///
            /// HasSearch, not a null test on Search: Search throws on a set that has none. Search
            /// sets are not counted here, because counting one runs its search; a selection set
            /// holds its items, so its count is a property read.
            /// </summary>
            private List<SetPick> ReadSets(Panel said)
            {
                var found = new List<SetPick>();

                if (_session == null) return found;

                IReadOnlyList<SetInFolder> sets;

                try
                {
                    sets = _session.Model.SetsInFolders();
                }
                catch (Exception error)
                {
                    said.Children.Add(Ui.Problem("Could not list the sets: " + Ui.Describe(error)));
                    return found;
                }

                foreach (var set in sets)
                {
                    string name;
                    string kind;
                    string items;

                    try
                    {
                        name = set.Set.DisplayName;
                    }
                    catch (Exception)
                    {
                        continue;
                    }

                    try
                    {
                        kind = set.Set.HasSearch ? "Search" : "Selection";
                    }
                    catch (Exception)
                    {
                        kind = "-";
                    }

                    try
                    {
                        items = kind == "Selection"
                            ? set.Set.GetSelectedItems().Count.ToString("N0", CultureInfo.InvariantCulture)
                            : "re-runs";
                    }
                    catch (Exception)
                    {
                        items = "-";
                    }

                    found.Add(new SetPick(name, set.Folder ?? string.Empty, kind, items));
                }

                return found;
            }

            /// <summary>Open the page on what the layer being edited already does.</summary>
            private static void Prefill(AppearanceLayer? editing, RadioButton keep, RadioButton everything,
                                        RadioButton selection, RadioButton sets, RadioButton own,
                                        List<SetPick> picks, HashSet<string> ticked, TextBox tab,
                                        TextBox property, ComboBox compare, TextBox value)
            {
                if (editing == null)
                {
                    selection.IsChecked = true;
                    return;
                }

                keep.IsChecked = true;

                var expression = editing.Target.Expression;
                if (expression == null) return;

                if (ReferenceEquals(expression, SetExpression.Everything)
                    || expression.Describe() == SetExpression.Everything.Describe())
                {
                    everything.IsChecked = true;
                    return;
                }

                var names = new List<string>();

                if (expression is SetReferenceExpression single) names.Add(single.SetId);
                else if (expression is OrExpression either && either.Parts.All(p => p is SetReferenceExpression))
                    names.AddRange(either.Parts.Cast<SetReferenceExpression>().Select(p => p.SetId));

                if (names.Count > 0)
                {
                    foreach (var pick in picks.Where(p => names.Contains(p.Name))) ticked.Add(pick.Trail);
                    sets.IsChecked = true;
                    return;
                }

                if (expression is ConditionExpression condition)
                {
                    tab.Text = condition.Condition.Category;
                    property.Text = condition.Condition.Property ?? string.Empty;
                    compare.SelectedItem = condition.Condition.Operator == SetOperator.Contains ? "contains" : "is";
                    value.Text = condition.Condition.Value ?? string.Empty;
                    own.IsChecked = true;
                }
            }

            /// <summary>What the chosen option covers, or null with the reason said.</summary>
            private static LayerTarget? Target(Session session, AppearanceLayer? editing, RadioButton keep,
                                               RadioButton everything, RadioButton selection, RadioButton sets,
                                               RadioButton own, List<SetPick> picks, HashSet<string> ticked,
                                               TextBox tab, TextBox property, ComboBox compare, TextBox value,
                                               Panel said)
            {
                if (keep.IsChecked == true && editing != null) return editing.Target;

                // Everything, which for a colour, a transparency or a hide is the same as everything
                // visible: an override on a hidden element changes nothing anyone sees.
                if (everything.IsChecked == true) return LayerTarget.Set(SetExpression.Everything, "everything visible");

                if (selection.IsChecked == true)
                {
                    var keys = session.Model.SelectedKeys();

                    if (keys.Count == 0)
                    {
                        said.Children.Add(Ui.Problem("Nothing is selected in the model."));
                        return null;
                    }

                    return LayerTarget.Elements(keys, Ui.Count(keys.Count, "selected element"))
                                      .WithRefs(session.Model.HostRefs(keys));
                }

                if (sets.IsChecked == true)
                {
                    var chosen = picks.Where(p => ticked.Contains(p.Trail)).ToList();

                    if (chosen.Count == 0)
                    {
                        said.Children.Add(Ui.Problem("Tick at least one set."));
                        return null;
                    }

                    // Or, not And: picking two sets means everything in either, and the sets named
                    // in one clause are intersected.
                    var parts = chosen.Select(p => SetExpression.InSet(p.Name, p.Name)).ToArray();

                    return LayerTarget.Set(parts.Length == 1 ? parts[0] : SetExpression.Or(parts),
                                           chosen.Count == 1
                                               ? chosen[0].Kind + " set: " + chosen[0].Name
                                               : Ui.Count(chosen.Count, "set"));
                }

                if (own.IsChecked == true)
                {
                    var category = (tab.Text ?? string.Empty).Trim();
                    var name = (property.Text ?? string.Empty).Trim();
                    var wanted = (value.Text ?? string.Empty).Trim();

                    if (category.Length == 0 || name.Length == 0 || wanted.Length == 0)
                    {
                        said.Children.Add(Ui.Problem("Fill in the property tab, the property and the value."));
                        return null;
                    }

                    var contains = (compare.SelectedItem as string) == "contains";

                    try
                    {
                        return LayerTarget.Set(
                            SetExpression.Where(category, name, contains ? SetOperator.Contains : SetOperator.Equals, wanted),
                            category + " " + name + (contains ? " contains " : " is ") + wanted);
                    }
                    catch (ArgumentException error)
                    {
                        said.Children.Add(Ui.Problem(error.Message));
                        return null;
                    }
                }

                said.Children.Add(Ui.Problem("Choose what the layer applies to."));
                return null;
            }

            // =================================================================================
            // <summary>The scan page.</summary>
            // =================================================================================

            private void ShowScan(Session session) => Show(ScanPage(session), main: false);

            private UIElement ScanPage(Session session)
            {
                // One read, no choice to make. The viewpoint open in Navisworks, and the default
                // 3D view, are read from the screen: that includes colours added after the
                // viewpoint was saved. Any other viewpoint is read from what it saved. Neither
                // walks the tree.
                var onScreen = _at == null || _at == session.Viewpoints.OnViewpoint;

                var how = KitLook.Hint(onScreen
                    ? "Reads what is hidden, coloured and transparent on screen now."
                    : "Reads what this viewpoint saved: the items it hides and the colours and "
                      + "transparency it overrides. Colours applied since it was saved are only on "
                      + "screen. To include them, open the viewpoint in Navisworks and scan again.");

                var progress = new StackPanel();
                var found = new StackPanel();
                var foot = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 14, 0, 0) };

                OriginReport? report = null;
                string? readAt = null;
                var fromRecord = false;
                string? unmatched = null;
                List<List<ScannedOrigin>>? groups = null;
                var ticked = new HashSet<int>();

                void DrawFound()
                {
                    found.Children.Clear();
                    foot.Children.Clear();

                    var cancel = Ui.Button("Cancel", ShowMain);

                    if (report == null)
                    {
                        foot.Children.Add(cancel);
                        return;
                    }

                    var origins = groups ?? (groups = Grouped(report.Origins));

                    if (origins.Count == 0)
                    {
                        // A saved viewpoint holds hidden items and colours only when Navisworks was
                        // set to save them at the time, and both options are off by default. An
                        // empty record is the usual answer, not a failure, so say what to do next.
                        var why = fromRecord && unmatched != null
                            ? KitLook.Hint(unmatched + " None of them could be turned into a layer. Scan "
                                           + "again with the viewpoint open in Navisworks, and report this.")
                            : fromRecord
                            ? KitLook.Hint(SceneName() + " saved no hidden items and no colour or transparency "
                                           + "overrides. Navisworks only saves them in a viewpoint when "
                                           + "\"Save Hide/Required Attributes\" and \"Override Material\" "
                                           + "are on (Options, Interface, Viewpoint Defaults). To read what "
                                           + "is on screen, open the viewpoint in Navisworks and scan again.")
                            : KitLook.Hint(unmatched ?? "Nothing on screen is hidden, coloured or transparent.");

                        found.Children.Add(KitLook.Box(KitLook.Caps("Found"), why));
                        foot.Children.Add(cancel);
                        return;
                    }

                    var list = new StackPanel();

                    for (var i = 0; i < origins.Count; i++)
                    {
                        var index = i;
                        var places = origins[i];
                        var origin = places[0].Origin;
                        var placed = Where(places);

                        var box = new CheckBox { IsChecked = ticked.Contains(index), VerticalAlignment = VerticalAlignment.Center };
                        AutomationProperties.SetName(box, "Add " + placed);
                        box.Checked += (_, __) => { ticked.Add(index); DrawFound(); };
                        box.Unchecked += (_, __) => { ticked.Remove(index); DrawFound(); };

                        var kind = origin.IsHidden
                            ? "Hidden"
                            : origin.Colour != null
                                ? "Colour"
                                : origin.Transparency != null
                                    ? ((int)Math.Round(origin.Transparency.Value * 100)).ToString(CultureInfo.InvariantCulture) + "% transparent"
                                    : "-";

                        var row = KitLook.Columns(KitLook.Px(24), KitLook.Px(24), KitLook.Fill,
                                                  KitLook.Px(110), KitLook.Px(64));
                        row.Children.Add(KitLook.At(box, 0, 0));
                        row.Children.Add(KitLook.At(KitLook.Swatch(origin.Colour, origin.IsHidden), 0, 1));

                        var path = KitLook.Mono(placed);
                        path.VerticalAlignment = VerticalAlignment.Center;

                        if (places.Count > 1)
                            path.ToolTip = string.Join("\n", places.Take(12).Select(p => p.Path))
                                           + (places.Count > 12 ? "\n..." : string.Empty);
                        row.Children.Add(KitLook.At(path, 0, 2));

                        var kindText = KitLook.Hint(kind);
                        kindText.VerticalAlignment = VerticalAlignment.Center;
                        row.Children.Add(KitLook.At(kindText, 0, 3));

                        var items = KitLook.Mono(places.Sum(p => p.Origin.Covers).ToString("N0", CultureInfo.InvariantCulture));
                        items.HorizontalAlignment = HorizontalAlignment.Right;
                        items.VerticalAlignment = VerticalAlignment.Center;
                        row.Children.Add(KitLook.At(items, 0, 4));

                        var band = new Border
                        {
                            Child = row,
                            Padding = new Thickness(10, 4, 10, 4),
                            BorderThickness = new Thickness(0, 1, 0, 0),
                        };

                        band.Tint(Border.BorderBrushProperty, "Bd");
                        if (ticked.Contains(index)) band.Tint(Border.BackgroundProperty, "AccentWash");
                        list.Children.Add(band);
                    }

                    var all = Ui.Button("All", () =>
                    {
                        for (var j = 0; j < origins.Count; j++) ticked.Add(j);
                        DrawFound();
                    });

                    var none = Ui.Button("None", () =>
                    {
                        ticked.Clear();
                        DrawFound();
                    });

                    var head = new DockPanel { LastChildFill = true };
                    var tools = KitLook.Across(all, none);
                    DockPanel.SetDock(tools, Dock.Right);
                    head.Children.Add(tools);
                    head.Children.Add(KitLook.Across(
                        KitLook.Caps("Found"),
                        KitLook.Pill(ticked.Count.ToString(CultureInfo.InvariantCulture) + " of "
                                     + origins.Count.ToString(CultureInfo.InvariantCulture) + " picked")));

                    var frame = new Border
                    {
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(6),
                        Child = new ScrollViewer
                        {
                            MaxHeight = 320,
                            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                            Content = list,
                        },
                    };

                    frame.Tint(Border.BorderBrushProperty, "Bd");

                    var exact = origins.All(g => g.All(o => o.Origin.IsRead));

                    found.Children.Add(KitLook.Box(
                        head,
                        readAt == null ? null : KitLook.Hint(readAt),
                        unmatched == null ? null : Ui.Note(unmatched),
                        frame,
                        KitLook.Hint(exact
                            ? "Each row becomes one layer. Places with the same override are one row. "
                              + "Read from the viewpoint's record, so the level is exact."
                            : "Each row becomes one layer. Places with the same override are one row. "
                              + "Hiding is recorded at the exact level; for colour the level is inferred.")));

                    var add = Ui.Primary(ticked.Count == 0 ? "Add nothing" : "Add " + Ui.Count(ticked.Count, "layer"),
                                         () => Adopt(session, origins, ticked, progress));
                    add.IsEnabled = ticked.Count > 0;

                    foot.Children.Add(add);
                    cancel.Margin = new Thickness(8, 0, 0, 0);
                    foot.Children.Add(cancel);
                }

                // A Runner, not a plain button: it carries the progress bar, the running count and
                // the Stop. A walk of the whole model with no way out is the freeze this page
                // exists to prevent.
                // The scan itself, with or without reading colours off the screen. Without is the
                // record only, and quick; with checks every visible element, and is offered only
                // when the record came back holding no colours.
                Action<Job, bool>? scan = null;

                scan = (job, colours) =>
                {
                    report = null;
                    groups = null;
                    readAt = null;
                    fromRecord = !onScreen;
                    unmatched = null;
                    ticked.Clear();
                    DrawFound();

                    {
                        job.Say(onScreen ? "Reading what is on screen..." : "Reading what the viewpoint saved...");

                        if (colours) job.Say("Reading the colours each element shows on screen...");

                        var read = onScreen
                            ? session.Viewpoints.ReadOnScreen(seen => job.Step(seen, colours ? "elements checked" : "records read"),
                                                              colours, job.Say)
                            : session.Viewpoints.ReadOrigins(_at!, seen => job.Step(seen, "records read"), job.Say);

                        if (read == null)
                        {
                            progress.Children.Add(Ui.Problem(session.Viewpoints.LastProblem
                                                             ?? "Navisworks would not report that viewpoint."));
                            return;
                        }

                        if (read.Stopped)
                        {
                            progress.Children.Add(Ui.Note("Stopped. Nothing was kept."));
                            return;
                        }

                        report = read;

                        unmatched = session.Viewpoints.LastProblem;
                    }
                    // Ticks are per row, and a row is a group of records with the same override.
                    // Grouped once here rather than on every redraw of the list.
                    groups = Grouped(report.Origins);
                    for (var j = 0; j < groups.Count; j++) ticked.Add(j);
                    DrawFound();

                    // Navisworks keeps a viewpoint's colours in its record but has been seen to hand
                    // back an empty list. What the screen shows is the other place they can be read.
                    var anyColour = report.Origins.Any(o => o.Origin.Colour != null || o.Origin.Transparency != null);

                    if (onScreen && !colours && !anyColour)
                        progress.Children.Add(Ui.Info(
                            "No colours or transparency came back with this view's record. They can be read from "
                            + "what each element shows on screen instead; that checks every visible element and "
                            + "can take a few minutes on a large model.",
                            "Read colours from the screen",
                            () => Ui.Run(progress, colourJob => scan!(colourJob, true))));
                };

                var run = Ui.Runner("Scan", progress, job => scan(job, false));

                DrawFound();

                var source = KitLook.Box(how, run);

                var title = KitLook.Title("Scan a viewpoint");
                var where = KitLook.Mono(SceneName());
                where.Margin = new Thickness(0, 2, 0, 0);

                var lede = KitLook.Hint("Finds the overrides already in the model and offers them as layers. "
                                        + "Nothing is changed until you add them.");
                lede.Margin = new Thickness(0, 6, 0, 0);

                source.Margin = new Thickness(0, 14, 0, 0);
                progress.Margin = new Thickness(0, 10, 0, 0);
                found.Margin = new Thickness(0, 10, 0, 0);

                return KitLook.Narrow(Ui.Stack(title, where, lede, source, progress, found, foot));
            }

            /// <summary>
            /// The ticked places, as layers of this viewpoint.
            ///
            /// Shallowest first, because the list is held bottom first and the last layer wins. A
            /// scan reports deepest first; the other way round, a storey-wide colour would sit above
            /// one applied to a branch inside it.
            /// </summary>
            /// <summary>
            /// The scan's places, one group per override.
            ///
            /// A viewpoint's record lists every item it hides one by one, so four thousand hidden
            /// items would otherwise be four thousand rows and four thousand layers. The same state
            /// in several places is one decision, and one layer can target all of them.
            /// </summary>
            private static List<List<ScannedOrigin>> Grouped(IReadOnlyList<ScannedOrigin> origins)
            {
                var groups = new List<List<ScannedOrigin>>();
                var index = new Dictionary<string, List<ScannedOrigin>>(StringComparer.Ordinal);

                foreach (var origin in origins)
                {
                    var state = origin.Origin.Describe();

                    if (!index.TryGetValue(state, out var group))
                    {
                        group = new List<ScannedOrigin>();
                        index[state] = group;
                        groups.Add(group);
                    }

                    group.Add(origin);
                }

                return groups;
            }

            /// <summary>Where a group's override was applied, as a row reads it.</summary>
            private static string Where(List<ScannedOrigin> places) =>
                places.Count == 1 ? places[0].Path : Ui.Count(places.Count, "place");

            private void Adopt(Session session, List<List<ScannedOrigin>> origins, HashSet<int> ticked, Panel progress)
            {
                var made = 0;
                var adding = new List<AppearanceLayer>();

                // Reading each place's key is a host call, and one row can hold thousands of
                // places, so it runs as a job with a progress line and a Stop.
                Ui.Run(progress, job =>
                {
                    var seen = 0;

                    foreach (var index in ticked.OrderBy(i => origins[i].Min(o => o.Origin.Depth)))
                    {
                        var places = origins[index];
                        var keys = new List<ElementKey>(places.Count);
                        var known = new HashSet<string>(StringComparer.Ordinal);

                        foreach (var place in places)
                        {
                            if (!job.Step(seen++, "places read")) return;

                            var key = place.Item.Key;
                            if (known.Add(key.ToString())) keys.Add(key);
                        }

                        adding.Add(places[0].Origin.AsLayer(keys, NewId("scanned", made), Where(places),
                                                            session.Model.HostRefs(keys)));
                        made++;
                    }
                });

                if (made == 0 || adding.Count != made) return;

                _layers.AddRange(adding);

                Save(session);
                Carry(Ui.Done("Added " + Ui.Count(made, "layer") + " from the scan."));
                ShowMain();
            }

            // =================================================================================
            // <summary>The copy page: another viewpoint on the left, its layers on the right.</summary>
            // =================================================================================

            private void ShowCopy(Session session) => Show(CopyPage(session), main: false);

            private UIElement CopyPage(Session session)
            {
                var others = _scenes.Where(s => s.Id != _at).ToList();
                var from = others.FirstOrDefault(s => s.Layers > 0) ?? others.FirstOrDefault();

                var ticked = new HashSet<string>(StringComparer.Ordinal);
                var theirs = new List<AppearanceLayer>();

                var sourceList = new StackPanel();
                var layerList = new StackPanel();
                var headLabel = KitLook.Caps(string.Empty);
                var headPill = KitLook.Pill(string.Empty);
                var bar = new Border { Margin = new Thickness(0, 12, 0, 0) }.Wearing("CardStyle");
                bar.Padding = new Thickness(12, 10, 12, 10);

                var append = new RadioButton { GroupName = "kit-copy", IsChecked = true };
                var replace = new RadioButton { GroupName = "kit-copy", Content = "Replace them" };

                void Load()
                {
                    theirs.Clear();
                    ticked.Clear();

                    if (from != null)
                    {
                        theirs.AddRange(StackLibrary.Read(Section(session), from.Id));
                        foreach (var layer in theirs) ticked.Add(layer.Id);
                    }
                }

                void DrawSources(string needle)
                {
                    sourceList.Children.Clear();

                    var wanted = (needle ?? string.Empty).Trim();

                    var shown = _scenes.Where(s => wanted.Length == 0
                                                   || s.Name.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0
                                                   || (s.Folder ?? string.Empty).IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0)
                                       .ToList();

                    foreach (var folder in shown.GroupBy(s => s.Folder ?? string.Empty))
                    {
                        if (folder.Key.Length > 0)
                        {
                            var heading = KitLook.Caps(folder.Key);
                            heading.Margin = new Thickness(12, 10, 12, 4);
                            sourceList.Children.Add(heading);
                        }

                        foreach (var scene in folder)
                        {
                            var target = scene.Id == _at;

                            var grid = KitLook.Columns(KitLook.Fill, KitLook.Px(34));
                            grid.Children.Add(KitLook.At(Ui.Stack(
                                KitLook.Body(scene.Name),
                                KitLook.Mono(target ? "copying into this one" : "saved viewpoint")), 0, 0));

                            var count = KitLook.Mono(scene.Layers == 0 ? string.Empty
                                                                       : scene.Layers.ToString(CultureInfo.InvariantCulture));
                            count.HorizontalAlignment = HorizontalAlignment.Right;
                            count.VerticalAlignment = VerticalAlignment.Center;
                            grid.Children.Add(KitLook.At(count, 0, 1));

                            var button = new Button
                            {
                                Content = grid,
                                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                                IsEnabled = !target,
                            }.Wearing("ListRow");

                            button.Padding = new Thickness(12, 6, 12, 6);
                            AutomationProperties.SetName(button, scene.Name);

                            var pick = scene;
                            button.Click += (_, __) =>
                            {
                                from = pick;
                                Load();
                                DrawSources(wanted);
                                DrawLayers();
                            };

                            var frame = new Border { Child = button, BorderThickness = new Thickness(3, 0, 0, 0) };

                            if (from != null && scene.Id == from.Id)
                            {
                                frame.Tint(Border.BackgroundProperty, "AccentWash");
                                frame.Tint(Border.BorderBrushProperty, "Accent");
                            }

                            sourceList.Children.Add(frame);
                        }
                    }
                }

                void DrawLayers()
                {
                    layerList.Children.Clear();

                    headLabel.Text = "Layers in " + (from?.Name ?? "-");

                    if (headPill.Child is TextBlock pill)
                        pill.Text = theirs.Count == 0
                            ? "none"
                            : ticked.Count.ToString(CultureInfo.InvariantCulture) + " of "
                              + theirs.Count.ToString(CultureInfo.InvariantCulture) + " picked";

                    if (theirs.Count == 0)
                    {
                        var empty = KitLook.Hint("That viewpoint has no layers.");
                        empty.Margin = new Thickness(12, 16, 12, 16);
                        layerList.Children.Add(empty);
                    }

                    foreach (var layer in theirs)
                    {
                        var box = new CheckBox { IsChecked = ticked.Contains(layer.Id), VerticalAlignment = VerticalAlignment.Center };
                        AutomationProperties.SetName(box, "Copy " + layer.Name);

                        var id = layer.Id;
                        box.Checked += (_, __) => { ticked.Add(id); DrawLayers(); };
                        box.Unchecked += (_, __) => { ticked.Remove(id); DrawLayers(); };

                        var row = KitLook.Columns(KitLook.Px(24), KitLook.Px(24), KitLook.Fill,
                                                  KitLook.Px(130), KitLook.Px(72));
                        row.Children.Add(KitLook.At(box, 0, 0));
                        row.Children.Add(KitLook.At(KitLook.Swatch(layer.Colour, layer.Visible == false), 0, 1));

                        var name = KitLook.Body(layer.Name);
                        name.VerticalAlignment = VerticalAlignment.Center;
                        row.Children.Add(KitLook.At(name, 0, 2));

                        var group = KitLook.Hint(layer.Group ?? "-");
                        group.VerticalAlignment = VerticalAlignment.Center;
                        row.Children.Add(KitLook.At(group, 0, 3));

                        var covers = KitLook.Mono(layer.Target.Expression == null
                            ? layer.Target.Keys.Count.ToString("N0", CultureInfo.InvariantCulture)
                            : "-");
                        covers.HorizontalAlignment = HorizontalAlignment.Right;
                        covers.VerticalAlignment = VerticalAlignment.Center;
                        row.Children.Add(KitLook.At(covers, 0, 4));

                        var band = new Border
                        {
                            Child = row,
                            Padding = new Thickness(12, 5, 12, 5),
                            BorderThickness = new Thickness(0, 1, 0, 0),
                        };

                        band.Tint(Border.BorderBrushProperty, "Bd");
                        if (ticked.Contains(layer.Id)) band.Tint(Border.BackgroundProperty, "AccentWash");
                        layerList.Children.Add(band);
                    }

                    DrawBar();
                }

                void DrawBar()
                {
                    append.Content = "Add above the " + Ui.Count(_layers.Count, "layer") + " already there";

                    var go = Ui.Primary(ticked.Count == 0 ? "Copy nothing" : "Copy " + Ui.Count(ticked.Count, "layer"), () =>
                    {
                        var copies = StackLibrary.Copy(theirs.Where(l => ticked.Contains(l.Id)).ToList(), session.NowTicks);
                        if (copies.Count == 0) return;

                        // Later layers take precedence, so "above" is the end of the list.
                        if (replace.IsChecked == true) _layers.Clear();
                        _layers.AddRange(copies);
                        _picked.Clear();

                        Save(session);
                        Carry(Ui.Done("Copied " + Ui.Count(copies.Count, "layer") + " from " + (from?.Name ?? "-") + "."));
                        ShowMain();
                    });

                    go.IsEnabled = ticked.Count > 0;

                    var cancel = Ui.Button("Cancel", ShowMain);
                    cancel.Margin = new Thickness(8, 0, 0, 0);

                    var right = KitLook.Across(go, cancel);
                    var left = KitLook.Across(append, replace);
                    foreach (FrameworkElement part in left.Children) part.VerticalAlignment = VerticalAlignment.Center;
                    left.Children[1].SetValue(FrameworkElement.MarginProperty, new Thickness(16, 0, 0, 0));

                    var dock = new DockPanel { LastChildFill = false };
                    DockPanel.SetDock(right, Dock.Right);
                    dock.Children.Add(right);
                    dock.Children.Add(left);

                    bar.Child = dock;
                }

                Load();

                var filter = Ui.Find("Filter viewpoints", DrawSources, 260);
                filter.HorizontalAlignment = HorizontalAlignment.Stretch;

                DrawSources(string.Empty);
                DrawLayers();

                var all = Ui.Button("All", () =>
                {
                    foreach (var layer in theirs) ticked.Add(layer.Id);
                    DrawLayers();
                });

                var none = Ui.Button("None", () =>
                {
                    ticked.Clear();
                    DrawLayers();
                });

                var leftCard = KitLook.Rows(KitLook.Auto, KitLook.Auto, KitLook.Fill);
                leftCard.Children.Add(KitLook.At(KitLook.Head(KitLook.Caps("Copy from"), null), 0));
                leftCard.Children.Add(KitLook.At(KitLook.Band(filter), 1));
                leftCard.Children.Add(KitLook.At(new ScrollViewer
                {
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Content = sourceList,
                }, 2));

                var rightCard = KitLook.Rows(KitLook.Auto, KitLook.Fill, KitLook.Auto);
                rightCard.Children.Add(KitLook.At(KitLook.Head(KitLook.Across(headLabel, headPill),
                                                               KitLook.Across(all, none)), 0));
                rightCard.Children.Add(KitLook.At(new ScrollViewer
                {
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Content = layerList,
                }, 1));
                rightCard.Children.Add(KitLook.At(KitLook.Band(KitLook.Hint(
                    "Copies get new ids and keep their group, so editing a copy does not affect the "
                    + "original."), ruledAbove: true), 2));

                var cards = KitLook.Columns(KitLook.Px(300), KitLook.Px(12), KitLook.Fill);
                cards.Children.Add(KitLook.At(KitLook.Card(leftCard), 0, 0));
                cards.Children.Add(KitLook.At(KitLook.Card(rightCard), 0, 2));

                var title = KitLook.Title("Copy layers");
                var into = KitLook.Hint("Into " + SceneName() + ", which has " + Ui.Count(_layers.Count, "layer")
                                        + " already.");
                into.Margin = new Thickness(0, 2, 0, 12);

                var root = KitLook.Rows(KitLook.Auto, KitLook.Auto, KitLook.Fill, KitLook.Auto);
                root.Margin = new Thickness(16);
                root.Children.Add(KitLook.At(title, 0));
                root.Children.Add(KitLook.At(into, 1));
                root.Children.Add(KitLook.At(cards, 2));
                root.Children.Add(KitLook.At(bar, 3));

                return root;
            }
        }
    }
}
