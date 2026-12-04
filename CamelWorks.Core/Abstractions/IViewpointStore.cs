using System;
using System.Collections.Generic;
using CamelWorks.Core.Clash;
using CamelWorks.Core.Identity;

namespace CamelWorks.Core.Abstractions
{
    /// <summary>
    /// Saved viewpoints, behind the seam.
    ///
    /// Behind this interface because saved viewpoints are a second appearance write channel: a
    /// viewpoint captures overrides, so restoring one changes what the Appearance Manager's stack
    /// says is true. Routing both through seams is what lets the arbitration between them be
    /// written once, in logic, and tested without a host.
    /// </summary>
    public interface IViewpointStore
    {
        /// <summary>Every saved viewpoint, in host order, flattened across folders.</summary>
        IReadOnlyList<SavedView> All();

        /// <summary>
        /// Save the current camera and appearance under a name, returning the new view - or null
        /// when the document would not take it, with <see cref="LastProblem"/> saying why.
        /// </summary>
        SavedView? SaveCurrent(string name, string? folder = null);

        /// <summary>Apply a saved viewpoint. This restores its overrides too — see the type remarks.</summary>
        bool Apply(string viewId);

        /// <summary>
        /// What a saved viewpoint records, read without applying it.
        ///
        /// Not a scan, and not the same shape of answer as scanning the live scene, because a
        /// viewpoint keeps better records than the document does. The document stores a colour on
        /// the geometry, so applying one to a storey pushes it down to every element and the level
        /// is recorded nowhere — scanning can only infer it back from the subtree. A viewpoint
        /// stores the override against the item it was applied to, so the level is the host's own
        /// answer. Every origin from here is therefore marked as read rather than worked out.
        ///
        /// It also costs nothing like a scan. The records are sparse — a list of the nodes that
        /// carry something — so there is no walk of the federation at all, only a count of what
        /// sits under each of the few nodes named.
        ///
        /// And it moves nothing. Reading a viewpoint by applying it would replace what is currently
        /// coloured and hidden, and nothing could put that back: whether the host captures
        /// appearance into a new viewpoint depends on its own "Save Hide/Required Attributes"
        /// option, which no plug-in controls.
        /// </summary>
        /// <param name="viewId">Which viewpoint.</param>
        /// <param name="step">
        /// Called with the number of records read so far. Returning false stops the read, and the
        /// report says it was stopped. A viewpoint can record thousands of items one by one.
        /// </param>
        /// <returns>
        /// What it records, or null when the viewpoint is not there or the host would not report
        /// it, with <see cref="LastProblem"/> saying which.
        /// </returns>
        /// <param name="say">Called with what the read is doing now, for the progress line.</param>
        OriginReport? ReadOrigins(string viewId, Func<int, bool>? step = null, Action<string>? say = null);

        /// <summary>
        /// What is hidden and overridden on screen now, read without walking the tree.
        ///
        /// For the viewpoint open in Navisworks and for the default 3D view, which keeps no record
        /// of its own. Colours applied after a viewpoint was saved are on screen but not in its
        /// record, so this is the read that finds them.
        /// </summary>
        /// <param name="step">Called with the records read so far; false stops the read.</param>
        /// <param name="shownColours">
        /// Also read colours from what each element shows, for a viewpoint whose record does not
        /// return its colours. That checks every element in the model, so it is asked for, not done
        /// by default.
        /// </param>
        /// <returns>What is on screen, or null when the host would not report it.</returns>
        /// <param name="say">Called with what the read is doing now, for the progress line.</param>
        OriginReport? ReadOnScreen(Func<int, bool>? step = null, bool shownColours = false, Action<string>? say = null);

        /// <summary>Rename a saved viewpoint.</summary>
        bool Rename(string viewId, string newName);

        /// <summary>
        /// Move a saved viewpoint into a folder, making the folder if it is not there.
        /// </summary>
        /// <param name="viewId">The viewpoint's path.</param>
        /// <param name="folder">The folder path, or null to move it to the top.</param>
        /// <returns>The viewpoint's new path, or null when it could not be moved.</returns>
        string? MoveTo(string viewId, string? folder);

        /// <summary>
        /// Give one viewpoint the overrides another one carries, keeping its own camera.
        ///
        /// The host cannot set a saved viewpoint's overrides directly, so this restores the source,
        /// puts the camera back where the target had it, and re-captures the target from that. The
        /// target's redlines are therefore replaced by the source's; the host's own replace does the
        /// same and there is no call that does not. Stated here because redlines cannot be
        /// recovered.
        /// </summary>
        /// <param name="fromViewId">The viewpoint whose overrides are wanted.</param>
        /// <param name="toViewId">The viewpoint to put them on.</param>
        /// <returns>True when it happened.</returns>
        bool CopyOverrides(string fromViewId, string toViewId);

        /// <summary>Delete a saved viewpoint.</summary>
        bool Delete(string viewId);

        /// <summary>
        /// Which saved viewpoint the host is on, or null when it is on none.
        ///
        /// Null is also the answer when the host cannot say — a document whose viewpoints carry no
        /// stable identity, or one that refuses the question. Null has to mean "do nothing" rather
        /// than "the default view", because the caller for this is a stack being applied
        /// automatically, and applying the wrong scene's stack is worse than applying none.
        ///
        /// Not called Current: checks/validate-nullable-args.py learns which member names are
        /// nullable strings from declarations across the whole repository, so a `string? Current`
        /// here would make every unrelated `.Current` in the product look nullable.
        /// </summary>
        string? OnViewpoint { get; }

        /// <summary>
        /// Be told when the host goes to a different saved viewpoint.
        ///
        /// One watcher at a time: a second call replaces the first, and null stops watching. That
        /// is deliberately not a subscribe/unsubscribe pair. A screen is rebuilt whenever its
        /// surface is, so a pair would need every screen to remember to let go, and the failure
        /// when one forgets is silent — handlers stack up and a single navigation applies a stack
        /// several times.
        ///
        /// The callback is handed the viewpoint now current, as <see cref="OnViewpoint"/> reports
        /// it. An implementation must NOT raise it for a viewpoint this product applied itself:
        /// <see cref="Apply"/> is how a stack gets onto a viewpoint, and a callback for it would
        /// make auto-applying a loop.
        ///
        /// It may arrive on any thread and while the host is mid-operation, so a caller marshals
        /// to its own thread and does its work after the host's own handling has finished.
        /// </summary>
        /// <param name="onWent">What to call, or null to stop.</param>
        void WatchViewpoint(Action<string?>? onWent);

        /// <summary>
        /// Why the document turned the last write away, or null when it took it.
        ///
        /// Saved viewpoints live in the document, so a published NWD refuses every one of them.
        /// A batch that made forty viewpoints in a file that kept none of them, and said it made
        /// forty, is worse than one that made none: the coordinator finds out next week.
        /// </summary>
        string? LastProblem { get; }
    }

    /// <summary>One saved viewpoint.</summary>
    public readonly struct SavedView
    {
        private readonly string? _id;
        private readonly string? _name;

        /// <summary>Host identity, stable for the life of the document.</summary>
        public string Id => _id ?? string.Empty;

        /// <summary>Display name.</summary>
        public string Name => _name ?? string.Empty;

        /// <summary>Containing folder, or null at the root.</summary>
        public string? Folder { get; }

        /// <summary>True when the viewpoint carries appearance overrides of its own.</summary>
        public bool HasOverrides { get; }

        /// <summary>
        /// True when the host reports native redlines on this viewpoint.
        ///
        /// Always false against Navisworks, and the reason is worth recording where somebody will
        /// look for it: a saved viewpoint's redlines come back as an <c>LcOpRedlineList</c>, which
        /// exposes no public member at all — not a count, not an enumerator. There is no call that
        /// answers "does this viewpoint have redlines on it", so nothing here can claim one does.
        /// The field stays because a host that could answer would fill it in.
        /// </summary>
        public bool HasRedlines { get; }

        /// <summary>Create a descriptor.</summary>
        public SavedView(string id, string name, string? folder, bool hasOverrides, bool hasRedlines)
        {
            _id = id; _name = name; Folder = folder; HasOverrides = hasOverrides; HasRedlines = hasRedlines;
        }

        /// <inheritdoc />
        public override string ToString() => Folder == null ? Name : Folder + "/" + Name;
    }
}
