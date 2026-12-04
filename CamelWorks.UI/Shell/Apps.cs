using System;
using System.Collections.Generic;
using System.Linq;

namespace CamelWorks.UI.Shell
{
    /// <summary>One tab of an app: how it reads on the strip, and the tool it shows.</summary>
    public sealed class AppTab
    {
        /// <summary>Name a tab.</summary>
        /// <param name="title">How it reads on the strip.</param>
        /// <param name="toolId">The tool it shows.</param>
        /// <param name="aside">
        /// True for a tool the job goes to and comes back from, rather than a step in it. The
        /// strip draws these apart from the rest, so the order of the ones that remain reads as
        /// the order of the work.
        /// </param>
        internal AppTab(string title, string toolId, bool aside = false)
        {
            Title = title;
            ToolId = toolId;
            IsAside = aside;
        }

        /// <summary>How the tab reads on the strip — short, because twelve apps share one voice.</summary>
        public string Title { get; }

        /// <summary>The tool the tab shows.</summary>
        public string ToolId { get; }

        /// <summary>
        /// True for a tool rather than a step: drawn apart from the tabs that carry the job.
        ///
        /// The Clash Manager's tabs are Create, Manage, Exchange and Report, in that order,
        /// because that is the order the work happens in. The matrix and the settings are neither
        /// first nor last in that job — they are gone to and come back from — so a strip that
        /// listed them in line would read as two steps nobody takes in sequence.
        /// </summary>
        public bool IsAside { get; }
    }

    /// <summary>
    /// One app of the suite: a name, a job, and its tabs.
    /// </summary>
    public sealed class App
    {
        internal App(string id, string title, string job, string family, params AppTab[] tabs)
        {
            Id = id;
            Title = title;
            Job = job;
            Family = family;
            Tabs = tabs;
        }

        /// <summary>What the code calls it.</summary>
        public string Id { get; }

        /// <summary>What the ribbon button and the title bar call it.</summary>
        public string Title { get; }

        /// <summary>The job, in one sentence, for the hub's directory and the button's tooltip.</summary>
        public string Job { get; }

        /// <summary>The skin family its accent is drawn in, such as <c>Coordinate</c>.</summary>
        public string Family { get; }

        /// <summary>The modes, left to right on the strip.</summary>
        public IReadOnlyList<AppTab> Tabs { get; }

        /// <inheritdoc />
        public override string ToString() => Title + " — " + Job;
    }

    /// <summary>
    /// The suite: eleven apps, flat, each a self-contained product.
    ///
    /// The fourth shape of the front end and the first one modelled on a collection the client
    /// named — the DiRoots plug-in suites, whose law is a flat row of named apps, each opening on
    /// its data with its modes as tabs across the top and its one action bottom-right.
    /// `CAMELWORKS_DESIGN.md` is the law this file implements.
    ///
    /// Tools keep their identity in <see cref="Tools"/>; an app decides where a tool appears,
    /// never what it is. Review, Section Box and Help live outside the table: the palette, the
    /// act and the lifeboat.
    ///
    /// There was a twelfth app, Issue Link, holding the ways a board left the product and came
    /// back: the report, BCF, the clash file, the merge and the penetration schedule. Every one
    /// of them is a way of writing or reading the work of some other app, and an app whose whole
    /// subject is other apps' files makes somebody leave the screen they are working on to save
    /// it. Each now sits with the work it is about - the four board ones in the clash manager,
    /// the schedule in Site Pack, where the rest of the paperwork is.
    /// </summary>
    public static class Apps
    {
        /// <summary>The apps, in ribbon order.</summary>
        public static IReadOnlyList<App> All { get; } = new[]
        {
            new App("clash", "Clash Manager",
                "Find what fights, and decide it.", "Coordinate",
                new AppTab("Create", "create"),
                new AppTab("Manage", "manage"),
                new AppTab("Filter", "rules"),
                new AppTab("Exchange", "exchange"),
                new AppTab("Report", "clashreport"),
                new AppTab("Clash matrix", "matrix", aside: true),
                new AppTab("Settings", "clashsettings", aside: true)),

            new App("issuemgr", "Issue Manager",
                "Everything raised on this job, in one register.", "Coordinate",
                new AppTab("Issues", "issuelist"),
                new AppTab("Import", "issuein"),
                new AppTab("Export", "issueout")),

            new App("audit", "Model Audit",
                "Whether this federation is fit to coordinate against.", "Project",
                new AppTab("Health", "health"),
                new AppTab("IDS", "ids"),
                new AppTab("Models", "models"),
                new AppTab("Broken Links", "links"),
                new AppTab("Project", "project")),

            new App("track", "Compare Track",
                "What changed, against what, since when.", "Compare",
                new AppTab("Compare", "compare"),
                new AppTab("Side by Side", "sidebyside"),
                new AppTab("Changes", "changes"),
                new AppTab("Freeze", "freeze"),
                new AppTab("Change Notice", "notice"),
                new AppTab("History", "history")),

            new App("data", "Data Manager",
                "What the elements carry, and the pen to fix it.", "Data",
                new AppTab("Properties", "data"),
                new AppTab("Write", "write"),
                new AppTab("Excel", "excel"),
                new AppTab("External Data", "datalink"),
                new AppTab("Levels & Zones", "levels"),
                new AppTab("Breakdown", "wbs")),

            new App("quantify", "Quantify",
                "Numbers out of the model, the way a bill wants them.", "Data",
                new AppTab("Takeoff", "takeoff"),
                new AppTab("Report Builder", "report"),
                new AppTab("Data Export", "exportsheet")),

            new App("sets", "Sets Manager",
                "The selections everything else works on.", "Sets",
                new AppTab("Builder", "sets"),
                new AppTab("From a Schedule", "schedule"),
                new AppTab("Generate Library", "setlib"),
                new AppTab("Organise", "restructure")),

            new App("scenes", "View Manager",
                "Saved viewpoints, and what each one hides and colours.", "Sets",
                new AppTab("Layers", "appearance"),
                new AppTab("Viewpoints", "viewpoints"),
                new AppTab("Settings", "scenesettings", aside: true)),

            new App("exports", "Export Kit",
                "The model as a file for other applications.", "Batch",
                new AppTab("IFC", "ifc"),
                new AppTab("GLB", "exportglb"),
                new AppTab("Drawing", "exportdxf"),
                new AppTab("Extract", "extract"),
                new AppTab("Compile", "compile")),

            new App("site", "Site Pack",
                "The model reaching the people building it.", "Batch",
                new AppTab("Setting Out", "setout"),
                new AppTab("Dimensions", "dimensions"),
                new AppTab("Weight", "weight"),
                new AppTab("Labels", "labels"),
                new AppTab("Penetrations", "penetrations"),
                new AppTab("Documents", "paperwork")),

            new App("automate", "Automate",
                "Doing all of it again next Friday, in one press.", "Automate",
                new AppTab("Jobs", "batch"),
                new AppTab("Graphs", "graph")),
        };

        /// <summary>Find an app by id.</summary>
        /// <param name="appId">The app's id.</param>
        public static App? Find(string? appId) =>
            appId == null ? null : All.FirstOrDefault(
                a => string.Equals(a.Id, appId, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// The app a tool sits in, or null for the four that sit in none — Review's palette,
        /// the two acts, and Help.
        /// </summary>
        /// <param name="toolId">The tool's id.</param>
        public static App? Of(string? toolId)
        {
            if (toolId == null) return null;

            return All.FirstOrDefault(a => a.Tabs.Any(
                t => string.Equals(t.ToolId, toolId, StringComparison.OrdinalIgnoreCase)));
        }
    }
}
