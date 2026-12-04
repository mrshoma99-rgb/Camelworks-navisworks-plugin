using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Navisworks.Api;
using CamelWorks.Core.Abstractions;
using CamelWorks.Core.Appearance;

namespace CamelWorks.Nav
{
    /// <summary>
    /// The document's saved viewpoints.
    ///
    /// Identified by their folder path rather than by index. The host's own collection renumbers
    /// whenever anything is added or removed, so an index captured a moment ago points elsewhere by
    /// the time it is used, which is how a "go to viewpoint" button shows the wrong view.
    ///
    /// Main thread only.
    /// </summary>
    public sealed class NavViewpointStore : IViewpointStore
    {
        private readonly NavDocument _document;

        /// <summary>Wrap a document.</summary>
        public NavViewpointStore(NavDocument document) =>
            _document = document ?? throw new ArgumentNullException(nameof(document));

        private Document Host => _document.Document;

        private string? _problem;

        /// <summary>
        /// How many of this product's own viewpoint applications are in flight.
        ///
        /// A counter rather than a flag because <see cref="CopyOverrides"/> applies two viewpoints
        /// inside one operation, and a flag cleared by the inner one would let the outer one's
        /// change through as if the user had made it.
        /// </summary>
        private int _applying;

        private Action<string?>? _watcher;

        /// <inheritdoc />
        public string? LastProblem => _problem;

        /// <summary>
        /// Do something to the document's saved viewpoints, and keep the reason when it will not.
        ///
        /// Every write here goes through this. Saved viewpoints live in the document, so on a
        /// published NWD every one of them is refused - and the batches that make forty at a time
        /// used to count forty successes they had never checked, or let a COM exception out into a
        /// panel as a stack trace.
        /// </summary>
        /// <param name="act">The write.</param>
        private bool Try(Action act)
        {
            _problem = null;

            try
            {
                act();
                return true;
            }
            catch (Exception error)
            {
                _problem = Explain(error);
                return false;
            }
        }

        /// <summary>A host refusal, in words a coordinator can act on.</summary>
        private string Explain(Exception error)
        {
            var said = (error.Message ?? string.Empty).Trim();

            var head = _document.Document.IsClear
                ? "There is no document to save a viewpoint into."
                : "This document would not take the viewpoint. A published NWD is a snapshot: "
                  + "saved viewpoints live in the document, so they cannot be written into one. "
                  + "Open the NWF the models were federated in.";

            return said.Length == 0 ? head : head + " The host said: " + said;
        }

        /// <inheritdoc />
        public IReadOnlyList<SavedView> All()
        {
            var views = new List<SavedView>();

            try
            {
                Collect(Host.SavedViewpoints.ToSavedItemCollection(), null, views);
            }
            catch (Exception)
            {
                // A document with no saved viewpoints. Not an error.
            }

            return views;
        }

        /// <inheritdoc />
        public SavedView? SaveCurrent(string name, string? folder = null)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("a viewpoint needs a name", nameof(name));

            // Ours: adding a viewpoint can make it the current one, and the watcher must not read
            // that as the user having navigated.
            _applying++;

            bool saved;

            try
            {
                saved = Try(() =>
                {
                    // Document.CurrentViewpoint is a Viewpoint, not a SavedViewpoint — the two are
                    // unrelated types, and only SavedViewpoint can go into the collection. So the
                    // live camera is copied and then wrapped, rather than cast.
                    var copy = new SavedViewpoint(Host.CurrentViewpoint.CreateCopy())
                    {
                        DisplayName = name,
                    };

                    Host.SavedViewpoints.AddCopy(copy);
                });
            }
            finally
            {
                _applying--;
            }

            return saved ? new SavedView(PathOf(folder, name), name, folder, false, false) : null;
        }

        /// <inheritdoc />
        public bool Apply(string viewId)
        {
            // The document's own viewpoint where it can be had, not the copy the saved-item
            // collection hands out: a copy has been seen to say it holds colours and return none.
            var found = FindLive(viewId) ?? Find(viewId);

            if (found == null)
            {
                _problem = "There is no saved viewpoint at \"" + viewId + "\".";
                return false;
            }

            // Ours, so the watcher stays quiet for it. A callback here would make a stack applied
            // on arriving at a viewpoint apply itself again, and again.
            _applying++;

            try
            {
                return Try(() => Host.SavedViewpoints.CurrentSavedViewpoint = found);
            }
            finally
            {
                _applying--;
            }
        }

        /// <inheritdoc />
        public string? OnViewpoint
        {
            get
            {
                try
                {
                    var current = Host.SavedViewpoints.CurrentSavedViewpoint;

                    if (current == null) return null;

                    var guid = current.Guid;

                    // No identity, no answer. Matching on the display name instead would find the
                    // wrong viewpoint in any document with two of the same name in two folders,
                    // and the caller for this applies a stack @ the wrong one is worse than none.
                    if (guid == Guid.Empty) return null;

                    string? found = null;

                    Walk(Host.SavedViewpoints.ToSavedItemCollection(), null, (item, path) =>
                    {
                        if (found == null && item.Guid == guid) found = path;
                    });

                    return found;
                }
                catch (Exception)
                {
                    // A host that will not say. Null means do nothing, which is the safe answer.
                    return null;
                }
            }
        }

        /// <inheritdoc />
        public void WatchViewpoint(Action<string?>? onWent)
        {
            var had = _watcher != null;

            _watcher = onWent;

            try
            {
                if (!had && onWent != null)
                    Host.SavedViewpoints.CurrentSavedViewpointChanged += Went;
                else if (had && onWent == null)
                    Host.SavedViewpoints.CurrentSavedViewpointChanged -= Went;
            }
            catch (Exception)
            {
                // A host that will not let us listen. Dropped rather than left half-subscribed,
                // so the caller's toggle reads as off and nothing fires.
                _watcher = null;
            }
        }

        private void Went(object sender, EventArgs e)
        {
            _ = sender;
            _ = e;

            // This product applying a viewpoint, not the user going to one.
            if (_applying > 0) return;

            var watcher = _watcher;

            if (watcher == null) return;

            try
            {
                watcher(OnViewpoint);
            }
            catch (Exception)
            {
                // A handler that throws inside a host event takes the message loop with it in some
                // versions. Whatever it wanted to do is lost; the host is not.
            }
        }

        /// <summary>
        /// What a saved viewpoint records, read without applying it.
        ///
        /// The host keeps better records on a viewpoint than it does on the document, and that is
        /// the whole value of this call. A document override lives on the geometry, so one applied
        /// to a storey is pushed down to every element under it and the level is recorded nowhere;
        /// scanning the live scene can only infer the level back from the subtree. A viewpoint
        /// stores each override against the item it was applied to — MaterialOverride.Item, and
        /// VisibilityOverrides.Hidden — so the level is the host's own answer, and every origin
        /// here is marked read rather than worked out.
        ///
        /// It also moves nothing. The records name only the nodes that carry something, so there
        /// is no walk of the federation. Each record counts as one item: counting the geometry
        /// under each would mean a subtree walk per record, and a viewpoint can record thousands.
        /// </summary>
        /// <param name="viewId">Which viewpoint.</param>
        /// <param name="step">Called with the records read so far; false stops the read.</param>
        /// <param name="say">Called with what the read is doing now, for the progress line.</param>
        public OriginReport? ReadOrigins(string viewId, Func<int, bool>? step = null, Action<string>? say = null)
        {
            _say = say;
            _clock.Restart();
            Say("Finding the viewpoint...");

            var found = Find(viewId);

            if (found == null)
            {
                _problem = "There is no saved viewpoint at \"" + viewId + "\".";
                return null;
            }

            return Read(found, "\"" + viewId + "\"", step, false, Find(viewId));
        }

        /// <inheritdoc />
        public OriginReport? ReadOnScreen(Func<int, bool>? step = null, bool shownColours = false, Action<string>? say = null)
        {
            _say = say;
            _clock.Restart();
            Say("Capturing the view...");

            SavedViewpoint? captured;

            try
            {
                // The host records what is hidden and overridden right now into a viewpoint
                // object, whatever its "Save Hide/Required Attributes" and "Override Material"
                // options say. That is the state on screen without walking the tree.
                captured = Host.SavedViewpoints.CaptureRuntimeOverrides() as SavedViewpoint;
            }
            catch (Exception e)
            {
                _problem = "Navisworks would not capture what is on screen: " + e.Message;
                return null;
            }

            if (captured == null)
            {
                _problem = "Navisworks would not capture what is on screen.";
                return null;
            }

            // A captured viewpoint is not part of the document, and the items it reports can be
            // copies that belong to no document, which Navisworks then refuses everywhere else. So
            // it is added to the saved viewpoints, read from there, and removed after, so that
            // what is read are the document's own items and nothing is left behind. The copy is
            // found again by a name nothing else carries: saved items in a published NWD can share
            // an empty Guid, so telling the new item apart by Guid found nothing.
            var marker = "CamelWorks scan " + Guid.NewGuid().ToString("N");

            SavedViewpoint? added = null;

            _applying++;

            try
            {
                var copy = (SavedViewpoint)captured.CreateCopy();
                copy.DisplayName = marker;

                Host.SavedViewpoints.AddCopy(Host.SavedViewpoints.RootItem, copy);

                added = Children(Host.SavedViewpoints.RootItem).OfType<SavedViewpoint>().LastOrDefault(
                    v => string.Equals(v.DisplayName, marker, StringComparison.Ordinal));

                if (added == null)
                {
                    _problem = "Navisworks would not add the captured view to the saved viewpoints, "
                               + "so what is on screen could not be read.";
                    return null;
                }

                Say("Captured and copied.");
                return Read(added, "the current view", step, shownColours, captured);
            }
            catch (Exception e)
            {
                _problem = "Navisworks would not report what is hidden and overridden on screen: " + e.Message;
                return null;
            }
            finally
            {
                if (added != null)
                {
                    try { Host.SavedViewpoints.Remove(Host.SavedViewpoints.RootItem, added); }
                    catch (Exception) { }
                }

                _applying--;
            }
        }

        private OriginReport? Read(SavedViewpoint found, string what, Func<int, bool>? step, bool screen = false,
                                   params SavedViewpoint?[] others)
        {
            var captureTime = _clock.Elapsed;
            _depths.Clear();
            _ownTicks = _wrapTicks = _depthTicks = 0;
            var origins = new List<ScannedOrigin>();
            var node = 0;
            var lost = 0;
            var read = 0;
            var stopped = false;
            var hiddenRecords = 0;
            var colourRecords = 0;
            var empty = 0;
            string? refused = null;

            // Hidden items and colours are read separately, so a host that refuses one still
            // answers the other, and the refusal is reported with its reason.
            try
            {
                var hidden = found.GetVisibilityOverrides();

                Say("Asking for the hidden items...");

                if (hidden != null)
                {
                    var total = hidden.Hidden.Count;

                    foreach (ModelItem item in hidden.Hidden)
                    {
                        if (step != null && !step(read++)) { stopped = true; break; }
                        hiddenRecords++;
                        if (hiddenRecords % 250 == 0) Say("Reading hidden items: " + hiddenRecords + " of " + total + ".");
                        if (!Add(origins, ref node, item, true, null, null)) lost++;
                    }
                }

                Say("Read " + hiddenRecords + " hidden items.");
            }
            catch (Exception e)
            {
                refused = "hidden items: " + e.Message;
            }

            // The colours are asked of every form of the viewpoint there is: the one read for the
            // hidden items, then the others the caller has (the document's copy, the raw capture of
            // the screen). Navisworks has been seen to say a viewpoint holds colour overrides and
            // return an empty list from one of them; what each one returned is reported.
            var hiddenTime = _clock.Elapsed;
            Say("Asking for the colours...");

            var askedOf = new List<string>();
            AppearanceOverrides? appearance = null;
            var suppliedBy = -1;
            var clock = System.Diagnostics.Stopwatch.StartNew();

            var sources = new List<SavedViewpoint> { found };
            foreach (var other in others) if (other != null) sources.Add(other);

            if (!stopped)
            {
                for (var i = 0; i < sources.Count && appearance == null; i++)
                {
                    try
                    {
                        var got = sources[i].GetAppearanceOverrides();
                        var count = got?.MaterialOverrides?.Count ?? 0;

                        askedOf.Add(count.ToString(System.Globalization.CultureInfo.InvariantCulture));

                        if (count > 0)
                        {
                            appearance = got;
                            suppliedBy = i;
                        }
                    }
                    catch (Exception e)
                    {
                        askedOf.Add("refused (" + e.Message + ")");
                    }
                }
            }

            var askedFor = clock.Elapsed;

            // Records naming items outside the document, waiting to be found by GUID in one pass.
            var direct = 0;
            var pending = new List<(Guid Guid, Colour? Colour, double? Transparency)>();

            try
            {
                if (appearance != null)
                    foreach (var over in appearance.MaterialOverrides)
                    {
                        if (step != null && !step(read++)) { stopped = true; break; }

                        colourRecords++;
                        if (colourRecords % 250 == 0)
                            Say("Reading colour records: " + colourRecords + " of " + appearance.MaterialOverrides.Count + ".");

                        if (over == null || over.Item == null || (over.Color == null && over.Transparency == null))
                        {
                            empty++;
                            continue;
                        }

                        // A transparency-only override has no colour.
                        var colour = over.Color == null ? (Colour?)null : NavValues.ToColour(over.Color);

                        // An item from outside the document waits for the one pass below. Looking
                        // each up on its own was a search of the model per record, and a view
                        // colouring a few thousand items took minutes.
                        var started = _clock.ElapsedTicks;
                        var own = _document.Own(over.Item, out var modelIndex);
                        _ownTicks += _clock.ElapsedTicks - started;

                        if (own == null)
                        {
                            var guid = SafeGuid(over.Item);
                            if (guid == Guid.Empty) lost++;
                            else pending.Add((guid, colour, over.Transparency));
                            continue;
                        }

                        direct++;
                        if (!Add(origins, ref node, own, false, colour, over.Transparency, owned: true, modelIndex: modelIndex)) lost++;
                    }
            }
            catch (Exception e)
            {
                refused = (refused == null ? string.Empty : refused + "; ") + "colours: " + e.Message;
            }

            var byGuid = 0;

            if (pending.Count > 0 && !stopped)
            {
                Say("Finding " + pending.Count + " coloured items by GUID in one pass of the model...");
                var wanted = new Dictionary<Guid, ModelItem?>();
                foreach (var p in pending) wanted[p.Guid] = null;

                var left = wanted.Count;

                try
                {
                    foreach (ModelItem item in Host.Models.RootItemDescendantsAndSelf)
                    {
                        var g = item.InstanceGuid;
                        if (g == Guid.Empty || !wanted.TryGetValue(g, out var already) || already != null) continue;

                        wanted[g] = item;
                        if (--left == 0) break;
                    }
                }
                catch (Exception e)
                {
                    refused = (refused == null ? string.Empty : refused + "; ") + "finding coloured items: " + e.Message;
                }

                foreach (var p in pending)
                {
                    if (wanted.TryGetValue(p.Guid, out var own) && own != null
                        && Add(origins, ref node, own, false, p.Colour, p.Transparency, owned: true))
                        byGuid++;
                    else
                        lost++;
                }
            }

            var colourTime = clock.Elapsed;

            // A viewpoint can hold colours that GetAppearanceOverrides does not return: Navisworks
            // says it has them and hands back an empty list. What is on screen can still be read,
            // because each item's geometry reports the colour it shows next to its own. Only for
            // the view on screen; a saved viewpoint that is not open shows none of its colours.
            var fromGeometry = 0;

            if (screen && !stopped && colourRecords == 0)
            {
                try
                {
                    fromGeometry = ReadShownColours(origins, ref node, ref lost, step, ref read, ref stopped);
                }
                catch (Exception e)
                {
                    refused = (refused == null ? string.Empty : refused + "; ") + "colours on screen: " + e.Message;
                }
            }

            if (refused != null && origins.Count == 0)
            {
                _problem = "Navisworks would not report what " + what + " records (" + refused + ").";
                return null;
            }

            // What was read, said in numbers whenever anything was left out, so an answer with no
            // colours can be told apart from a record that holds none.
            var notes = new List<string>();
            var n = System.Globalization.CultureInfo.InvariantCulture;

            if (lost > 0)
                notes.Add(lost.ToString(n) + " records name items that could not be found in the model.");

            if (empty > 0)
                notes.Add(empty.ToString(n) + " of " + colourRecords.ToString(n)
                          + " colour records named no item or no colour.");

            if (colourRecords == 0 && fromGeometry == 0 && SafeHasColours(found))
                notes.Add("Navisworks says " + what + " holds colour overrides, but its list of them came back empty "
                          + "(entries returned, by each form of the viewpoint asked: " + string.Join(", ", askedOf) + ")."
                          + (screen ? " No visible element on screen shows a colour or transparency other than the model's own either." : string.Empty));

            if (refused != null)
                notes.Add("Navisworks refused part of the read (" + refused + ").");

            // Where the colours came from and what they cost, whenever that was noticeable or
            // anything had to be looked up: the numbers to go on if a scan is slow.
            notes.Add("Time taken: " + Seconds(captureTime) + " to capture, " + Seconds(hiddenTime - captureTime)
                      + " for " + hiddenRecords.ToString(n) + " hidden items, " + Seconds(colourTime - hiddenTime)
                      + " for " + colourRecords.ToString(n) + " colour records. Of that, "
                      + Seconds(Ticks(_ownTicks)) + " finding the document's items, " + Seconds(Ticks(_wrapTicks))
                      + " keying them, " + Seconds(Ticks(_depthTicks)) + " measuring depth.");

            if (colourRecords > 0 && (pending.Count > 0 || colourTime.TotalSeconds >= 5))
                notes.Add("Colours came from form " + (suppliedBy + 1).ToString(n) + " of the viewpoint ("
                          + string.Join(", ", askedOf) + " entries returned); " + direct.ToString(n)
                          + " named document items, " + byGuid.ToString(n) + " were found by GUID in one pass. "
                          + "Asking took " + askedFor.TotalSeconds.ToString("0.0", n) + " s, reading "
                          + (colourTime - askedFor).TotalSeconds.ToString("0.0", n) + " s.");

            _problem = notes.Count == 0
                ? null
                : "Read " + hiddenRecords.ToString(n) + " hidden and " + (colourRecords + fromGeometry).ToString(n)
                  + " colour records. " + string.Join(" ", notes);

            // Deepest first, as a scan reports them, because that is the order layers go in.
            var ordered = origins.OrderByDescending(o => o.Origin.Depth)
                                 .ThenByDescending(o => o.Origin.Covers)
                                 .ToList();

            // Nothing was walked: the records name their own nodes, so there is no element count
            // to report and nothing that could have been stopped part way.
            return new OriginReport(ordered, 0, ordered.Count, stopped);
        }

        /// <summary>
        /// Adds an origin for each item whose geometry shows a colour or transparency other than the
        /// one the model gave it, which is what a viewpoint's colour overrides do once it is on
        /// screen. Returns how many were found.
        /// </summary>
        private int ReadShownColours(List<ScannedOrigin> origins, ref int node, ref int lost,
                                     Func<int, bool>? step, ref int read, ref bool stopped)
        {
            var found = 0;

            // A walk down from the model roots that skips whatever is hidden: a hidden branch shows
            // no colour, and on a viewpoint that hides a good part of the model that is most of
            // the walk saved. Each node's children are taken as a list before anything is done
            // with them, so nothing is enumerated while the progress line lets Navisworks run.
            var stack = new Stack<ModelItem>();
            foreach (ModelItem root in Host.Models.RootItems) stack.Push(root);

            while (stack.Count > 0)
            {
                var item = stack.Pop();

                if (step != null && !step(read++)) { stopped = true; break; }

                if (item.IsHidden) continue;

                var children = item.Children.ToList();

                if (children.Count > 0)
                {
                    for (var i = children.Count - 1; i >= 0; i--) stack.Push(children[i]);
                    continue;
                }

                if (!item.HasGeometry) continue;

                var geometry = item.Geometry;
                if (geometry == null) continue;

                // Against the original, not the permanent value: Navisworks puts a viewpoint's colours
                // on as ordinary overrides, so the permanent value is the override itself and
                // comparing with it found nothing.
                var colour = Same(geometry.ActiveColor, geometry.OriginalColor)
                    ? (Colour?)null
                    : NavValues.ToColour(geometry.ActiveColor);

                var transparency = Math.Abs(geometry.ActiveTransparency - geometry.OriginalTransparency) < 0.002
                    ? (double?)null
                    : geometry.ActiveTransparency;

                if (colour == null && transparency == null) continue;

                found++;
                if (!Add(origins, ref node, item, false, colour, transparency)) lost++;
            }

            return found;
        }

        private static bool Same(Color? a, Color? b)
        {
            if (a == null || b == null) return a == null && b == null;

            const double near = 1.0 / 512;

            return Math.Abs(a.R - b.R) < near && Math.Abs(a.G - b.G) < near && Math.Abs(a.B - b.B) < near;
        }

        private readonly System.Diagnostics.Stopwatch _clock = new System.Diagnostics.Stopwatch();
        private readonly Dictionary<ModelItem, int> _depths = new Dictionary<ModelItem, int>();
        private long _ownTicks;
        private long _wrapTicks;
        private long _depthTicks;
        private Action<string>? _say;

        /// <summary>Tell the progress line what the read is doing, with the time so far.</summary>
        private void Say(string what) =>
            _say?.Invoke(what + " (" + Seconds(_clock.Elapsed) + ")");

        private static TimeSpan Ticks(long stopwatchTicks) =>
            TimeSpan.FromSeconds(stopwatchTicks / (double)System.Diagnostics.Stopwatch.Frequency);

        private static string Seconds(TimeSpan span) =>
            span.TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s";

        private static Guid SafeGuid(ModelItem item)
        {
            try { return item.InstanceGuid; }
            catch (Exception) { return Guid.Empty; }
        }

        private static bool SafeHasColours(SavedViewpoint view)
        {
            try { return view.ContainsAppearanceOverrides; }
            catch (Exception) { return false; }
        }

        /// <summary>One of a viewpoint's records, as an origin at the node it names.</summary>
        private bool Add(List<ScannedOrigin> origins, ref int node, ModelItem item,
                         bool hidden, Colour? colour, double? transparency, bool owned = false,
                         int modelIndex = -1)
        {
            // An item outside the document - the raw capture of the screen hands those out - is
            // looked up again by its key, which for an element with a GUID is a native search. One
            // that cannot be found is counted with the lost, rather than turned into a layer that
            // Navisworks will refuse. No index is built for it: that is a walk of the federation.
            // A caller that already holds the document's own item says so, so it is not looked up
            // a second time: one look-up per record is the cost of a scan.
            var looked = _clock.ElapsedTicks;
            var mine = owned ? item : _document.Own(item, out modelIndex);
            _ownTicks += _clock.ElapsedTicks - looked;

            if (mine != null)
            {
                item = mine;
            }
            else
            {
                ModelItem? own = null;

                try
                {
                    using (_document.WithoutIndex())
                        own = (_document.Resolve(NavKeys.Of(item)) as NavModelItem)?.Item;
                }
                catch (Exception)
                {
                    own = null;
                }

                own = own == null ? null : _document.Own(own);
                if (own == null) return false;

                item = own;
            }

            var wrapping = _clock.ElapsedTicks;
            var wrapped = _document.WrapAt(item, modelIndex);
            _wrapTicks += _clock.ElapsedTicks - wrapping;

            if (!(wrapped is IModelItem ours)) return false;

            // Remembered, so a layer made from this record finds its items again without an
            // index of the federation. Turning such a layer off re-applies the stack, and that
            // resolves every key the layer names.
            _document.RememberOwn(ours.Key, item);

            // One per record, not a count of the elements under it. Counting meant walking the
            // subtree of every record, and a viewpoint that hides four thousand items one by one
            // made that four thousand walks with nothing on screen to say so.
            var measuring = _clock.ElapsedTicks;
            var depth = Depth(item);
            _depthTicks += _clock.ElapsedTicks - measuring;

            origins.Add(new ScannedOrigin(ours, new AppearanceOrigin(
                node++, depth, 1, hidden, colour, transparency, isRead: true)));

            return true;
        }

        /// <summary>How deep a node is, a model root being zero.</summary>
        private int Depth(ModelItem item)
        {
            // Siblings share a parent, and a viewpoint that colours fifty thousand items colours
            // them in a few hundred places. Each parent's depth is worked out once and kept, so
            // a record costs one step up instead of a walk to the root. Items are dictionary keys
            // by NativeHandle.Equals and GetHashCode, which compare the native object.
            try
            {
                if (_depths.TryGetValue(item, out var known)) return known;

                var parent = item.Parent;
                var depth = parent == null ? 0 : Depth(parent) + 1;

                _depths[item] = depth;
                return depth;
            }
            catch (Exception)
            {
                // A node the host will not walk up. Zero reads as a model root, which puts it at
                // the bottom of the order rather than losing the row.
                return 0;
            }
        }

        /// <inheritdoc />
        public bool Rename(string viewId, string newName)
        {
            if (string.IsNullOrWhiteSpace(newName)) throw new ArgumentException("a viewpoint needs a name", nameof(newName));

            var found = Find(viewId);

            if (found == null)
            {
                _problem = "There is no saved viewpoint at \"" + viewId + "\".";
                return false;
            }

            // EditDisplayName, not remove-then-add. The collection edits the item where it stands,
            // so a bulk rename of forty viewpoints leaves all forty in the order the coordinator
            // put them in — where remove-then-add moves each one to the end of its folder and
            // reverses the list as a side effect of doing its job.
            return Try(() => Host.SavedViewpoints.EditDisplayName(found, newName));
        }

        /// <inheritdoc />
        public string? MoveTo(string viewId, string? folder)
        {
            var found = Find(viewId);
            if (found == null) return null;

            var name = found.DisplayName ?? string.Empty;

            // Compared as paths rather than as objects. The host hands back a fresh wrapper around
            // the same native folder on every access, so ReferenceEquals says "different" about
            // two handles on one folder — and the viewpoint would be taken out of its position and
            // put back at the end of the folder it was already in.
            var here = FolderOf(viewId);
            var there = string.IsNullOrWhiteSpace(folder) ? null : folder!.Trim().Trim('/');

            if (string.Equals(here ?? string.Empty, there ?? string.Empty, StringComparison.OrdinalIgnoreCase))
                return PathOf(there, name);

            // Added first, then the original removed. The other order loses the viewpoint
            // outright when the document takes the removal and refuses the copy - which is
            // exactly what a read-only document does.
            var moved = Try(() =>
            {
                var wanted = Folder(there);

                var copy = (SavedViewpoint)found.CreateCopy();
                copy.DisplayName = name;

                Host.SavedViewpoints.AddCopy(wanted, copy);
                Host.SavedViewpoints.Remove(Parent(found), found);
            });

            return moved ? PathOf(there, name) : null;
        }

        /// <inheritdoc />
        public bool CopyOverrides(string fromViewId, string toViewId)
        {
            if (string.Equals(fromViewId, toViewId, StringComparison.OrdinalIgnoreCase)) return false;

            var source = Find(fromViewId);
            var target = Find(toViewId);

            if (source == null || target == null) return false;

            var parent = Parent(target);
            var index = IndexOf(parent, target);

            if (index < 0) return false;

            var name = target.DisplayName ?? string.Empty;

            // The camera has to be read before the source is applied, because applying it is what
            // moves the camera.
            var camera = target.Viewpoint?.CreateCopy();

            // Ours, for the whole operation: this applies the source and then captures, so the
            // watcher must stay quiet across both. A flag cleared by the inner change would let
            // the outer one through as if the user had navigated.
            _applying++;

            try
            {
                // Restore the source: this is what puts its overrides into the running view, and
                // it is the only way to get them onto another viewpoint — GetAppearanceOverrides
                // reads a viewpoint's own records, which is what ReadOrigins uses, but nothing
                // writes them onto a different one.
                Host.SavedViewpoints.CurrentSavedViewpoint = source;

                // Camera back to where the target had it, so this copies the overrides and not the
                // view. A "copy overrides" that quietly moved the camera would be a different
                // feature.
                if (camera != null) Host.CurrentViewpoint.CopyFrom(camera);

                var made = Host.SavedViewpoints.CaptureRuntimeOverrides();

                // CaptureRuntimeOverrides rather than ReplaceFromCurrentView: the latter is
                // documented as updating the viewpoint, redlines and visibility, and says nothing
                // about material overrides. Half of "copy overrides" is not the feature.
                if (made == null) return false;

                made.DisplayName = name;

                // In place, at the same index, so the target keeps its position in the folder.
                Host.SavedViewpoints.ReplaceWithCopy(parent, index, made);
                return true;
            }
            finally
            {
                _applying--;
            }
        }

        /// <summary>Find or make the folder chain, and hand back the group to add into.</summary>
        private GroupItem Folder(string? path)
        {
            GroupItem parent = Host.SavedViewpoints.RootItem;

            if (string.IsNullOrWhiteSpace(path)) return parent;

            foreach (var wanted in path!.Split('/'))
            {
                if (string.IsNullOrWhiteSpace(wanted)) continue;

                var name = wanted.Trim();

                var found = Children(parent).OfType<FolderItem>().FirstOrDefault(
                    f => string.Equals(f.DisplayName, name, StringComparison.OrdinalIgnoreCase));

                if (found == null)
                {
                    Host.SavedViewpoints.AddCopy(parent, new FolderItem { DisplayName = name });

                    found = Children(parent).OfType<FolderItem>().LastOrDefault(
                        f => string.Equals(f.DisplayName, name, StringComparison.OrdinalIgnoreCase));

                    // The host refused the folder. The root is a worse answer than the folder asked
                    // for and a much better one than losing the viewpoint.
                    if (found == null) return parent;
                }

                parent = found;
            }

            return parent;
        }

        /// <summary>The group an item sits in, or the root.</summary>
        private GroupItem Parent(SavedItem item)
        {
            try { return item.Parent ?? Host.SavedViewpoints.RootItem; }
            catch (Exception) { return Host.SavedViewpoints.RootItem; }
        }

        /// <summary>Where an item sits in its group, or -1.</summary>
        private static int IndexOf(GroupItem group, SavedItem item)
        {
            var children = Children(group);

            for (var i = 0; i < children.Count; i++)
                if (ReferenceEquals(children[i], item)
                    || string.Equals(children[i].DisplayName, item.DisplayName, StringComparison.Ordinal))
                    return i;

            return -1;
        }

        /// <summary>The children of a group, as a list, and empty rather than null.</summary>
        private static IReadOnlyList<SavedItem> Children(GroupItem? group)
        {
            var items = new List<SavedItem>();

            if (group?.Children == null) return items;

            foreach (SavedItem child in group.Children) items.Add(child);

            return items;
        }

        /// <inheritdoc />
        public bool Delete(string viewId)
        {
            var found = Find(viewId);

            if (found == null)
            {
                _problem = "There is no saved viewpoint at \"" + viewId + "\".";
                return false;
            }

            return Try(() => Host.SavedViewpoints.Remove(found));
        }

        private SavedViewpoint? FindLive(string viewId)
        {
            if (string.IsNullOrWhiteSpace(viewId)) return null;

            try
            {
                var root = Host.SavedViewpoints.RootItem;
                if (root?.Children == null) return null;

                SavedViewpoint? match = null;
                Walk(root.Children, null, (item, path) =>
                {
                    if (match == null && string.Equals(path, viewId, StringComparison.OrdinalIgnoreCase)) match = item;
                });

                return match;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private SavedViewpoint? Find(string viewId)
        {
            if (string.IsNullOrWhiteSpace(viewId)) return null;

            SavedViewpoint? match = null;
            Walk(Host.SavedViewpoints.ToSavedItemCollection(), null, (item, path) =>
            {
                if (match == null && string.Equals(path, viewId, StringComparison.OrdinalIgnoreCase)) match = item;
            });

            return match;
        }

        private static void Collect(SavedItemCollection items, string? folder, List<SavedView> views)
        {
            Walk(items, folder, (item, path) =>
                views.Add(new SavedView(path, item.DisplayName ?? string.Empty, FolderOf(path),
                                        HasOverrides(item),
                                        // Not knowable. See SavedView.HasRedlines for why.
                                        false)));
        }

        /// <summary>
        /// Whether a viewpoint carries appearance state of its own.
        ///
        /// Both kinds count. A viewpoint that only hides things changes what the Appearance stack
        /// says is true just as surely as one that recolours them, and a list that flagged the
        /// second but not the first would let the more common one through unannounced.
        /// </summary>
        private static bool HasOverrides(SavedViewpoint item)
        {
            try { return item.ContainsAppearanceOverrides || item.ContainsVisibilityOverrides; }
            catch (Exception) { return false; }
        }

        private static void Walk(SavedItemCollection items, string? folder, Action<SavedViewpoint, string> visit)
        {
            foreach (SavedItem item in items)
            {
                if (item is SavedViewpoint viewpoint)
                {
                    visit(viewpoint, PathOf(folder, viewpoint.DisplayName ?? string.Empty));
                }
                else if (item is FolderItem nested && nested.Children != null)
                {
                    Walk(nested.Children, PathOf(folder, nested.DisplayName ?? string.Empty), visit);
                }
            }
        }

        private static string PathOf(string? folder, string name) =>
            string.IsNullOrEmpty(folder) ? name : folder + "/" + name;

        private static string? FolderOf(string path)
        {
            var cut = path.LastIndexOf('/');
            return cut < 0 ? null : path.Substring(0, cut);
        }
    }
}
