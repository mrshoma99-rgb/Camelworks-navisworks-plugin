using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CamelWorks.Core.Abstractions;
using CamelWorks.Core.Appearance;
using CamelWorks.Core.Identity;
using CamelWorks.Core.Project;
using CamelWorks.Core.Report;
using CamelWorks.Core.Sets;
using CamelWorks.Core.Store;
using CamelWorks.Nav;

namespace CamelWorks.UI.Views
{
    /// <summary>
    /// The Sets &amp; Views workspace: build sets by rule, decide what the model looks like, and keep
    /// viewpoints in order.
    /// </summary>
    public static class SetsViews
    {
        private const string WholeModel = "Everything loaded";
        private const string Selection = "Current selection";

        /// <summary>The boolean set builder.</summary>
        public static UIElement Builder() => new SetBuilderScreen().Build();


        /// <summary>Bulk viewpoint operations.</summary>
        // ===================================================================================
        // Set builder
        // ===================================================================================

        /// <summary>
        /// The set builder, held as a small object rather than a function because it edits a list
        /// the screen redraws itself from.
        ///
        /// The editor's shape is disjunctive normal form: groups are ORed, conditions inside a
        /// group are ANDed, and any condition can be negated. That is not a simplification of
        /// boolean algebra but all of it, and it is the exact shape the host can run, so what the
        /// user builds and what Navisworks executes are the same structure.
        /// </summary>
        private sealed class SetBuilderScreen
        {
            private readonly List<List<Condition>> _groups = new List<List<Condition>> { new List<Condition>() };
            private readonly StackPanel _editor = Ui.Stack();
            private readonly StackPanel _results = Ui.Stack();
            private readonly StackPanel _saved = Ui.Stack();
            private readonly TextBox _name = Ui.Text("New set", null, Ui.Wide.Phrase);

            private sealed class Condition
            {
                internal bool Negated;
                internal string Category = "Element";
                internal string Property = "Category";
                internal SetOperator Operator = SetOperator.Equals;
                internal string Value = string.Empty;
                internal string? SetReference;
            }

            internal UIElement Build()
            {
                var session = Host.Current;

                if (session == null)
                    return Bench.Surface(null, null, Ui.Stack(Ui.Empty("No model is open.", Host.NoModel)));

                Redraw();
                RedrawSaved(session);

                // The expression being built is the working material, so it lives on the stage
                // with its dry run and its live count. The scalar inputs - the name, the bulk
                // ways in - are the setup column, and publishing is the one act at its foot.
                return Bench.Surface(Setup(session), Publish(session), Stage(session));
            }

            /// <summary>
            /// The scalar inputs: what the set is called, and the doors to the bulk tools.
            ///
            /// This screen makes one set from an expression, which is the right tool for the set
            /// somebody is thinking about now. The six disciplines' worth a job starts with arrive
            /// as a spreadsheet and want reading, not retyping — and the whole tree at once wants
            /// its own window — so both are a button here rather than a screen.
            /// </summary>
            private UIElement Setup(Session session)
            {
                var save = Ui.Button("Save to project", () =>
                {
                    _results.Children.Clear();

                    var library = SetLibrary.FromJson(session.Store.Section(ProjectStore.SetsSection)["items"]);
                    var title = _name.Text.Trim();

                    if (title.Length == 0)
                    {
                        _results.Children.Add(Ui.Line("Give the set a name first.", 0.8));
                        return;
                    }

                    var existing = library.Sets.FirstOrDefault(
                        s => string.Equals(s.Name, title, StringComparison.OrdinalIgnoreCase));

                    library.Put(new SavedSet(existing?.Id ?? library.NextId("set"), title, Expression()));

                    session.Store.Section(ProjectStore.SetsSection).Set("items", library.ToJson());

                    _results.Children.Add(session.Store.Save()
                        ? Ui.Done("Saved.")
                        : Ui.Problem(session.Store.LastSaveProblem ?? "Could not write the project file."));

                    RedrawSaved(session);
                });

                var schedule = Ui.Button("From a schedule...", () =>
                {
                    var problem = ToolViews.Open("schedule");
                    if (problem != null) _results.Children.Add(Ui.Problem(problem));
                });

                var reshape = Ui.Button("Rebuild the tree...", () =>
                {
                    var problem = ToolViews.Open("restructure");
                    if (problem != null) _results.Children.Add(Ui.Problem(problem));
                });

                return Ui.Stack(
                    Bench.Group(string.Empty,
                        Ui.Field("Name", _name, "how it reads in the Navisworks selection tree"),
                        save),
                    Bench.Group("Many sets at once",
                        schedule,
                        reshape));
            }

            /// <summary>The one act the tool exists for: the rule, into the selection tree.</summary>
            private UIElement Publish(Session session) =>
                Ui.Runner("Publish as a Navisworks set", _results, job =>
                {
                    var title = _name.Text.Trim();

                    if (title.Length == 0)
                    {
                        _results.Children.Add(Ui.Line("Give the set a name first.", 0.8));
                        return;
                    }

                    job.Say("Searching...");
                    var outcome = session.Search.Publish(title, DnfCompiler.Compile(Expression()));

                    if (outcome.Problem != null)
                    {
                        _results.Children.Add(Ui.Problem(outcome.Problem));
                        return;
                    }

                    _results.Children.Add(Ui.Line(
                        "Published \"" + title + "\" — " + outcome, 1, true));

                    _results.Children.Add(outcome.IsLive
                        ? Ui.Note("Saved as a search set: it re-runs, so elements added later appear in it.")
                        : Ui.Note("Saved as a selection set holding these exact elements. This rule needs more "
                                  + "than one search, and Navisworks search sets can only hold one."));

                    // The set is the input to half the suite, and the screen used to end here —
                    // published into the tree with nothing saying what the week does with it next.
                    // These are the three tabs whose first question is "which set".
                    _results.Children.Add(Ui.Line(
                        "\"" + title + "\" is in the selection tree now, where the rest of the suite "
                        + "can pick it up.", 0.8));

                    _results.Children.Add(Ui.Across(
                        Ui.Button("Colour it...",
                                  () => Ui.Told(Shell.AppWindow.Show("scenes", "appearance"))),
                        Ui.Button("Take it off",
                                  () => Ui.Told(Shell.AppWindow.Show("quantify", "takeoff"))),
                        Ui.Button("Extract it as a model",
                                  () => Ui.Told(Shell.AppWindow.Show("exports", "extract")))));
                });

            /// <summary>
            /// The stage: the rule as it stands, its dry run, and the sets already kept.
            /// </summary>
            private UIElement Stage(Session session)
            {
                var preview = Ui.Runner("Select what it catches", _results, primary: false, work: job =>
                {
                    var plan = DnfCompiler.Compile(Expression());

                    _results.Children.Add(Ui.Line(plan.Explain(), 1, true));

                    foreach (var warning in plan.Warnings) _results.Children.Add(Ui.Note(warning));

                    if (plan.MatchesNothing)
                    {
                        _results.Children.Add(Ui.Empty("Matches nothing.",
                            "The rule contradicts itself — a condition and its negation are both required."));
                        return;
                    }

                    job.Say("Searching...");
                    var outcome = session.Search.Run(plan);

                    _results.Children.Add(Ui.Line(Ui.Count(outcome.Count, "element") + " found", 1, true));

                    foreach (var note in outcome.Notes.Skip(plan.Warnings.Count))
                        _results.Children.Add(Ui.Note(note));

                    if (outcome.Count > 0) session.Model.Select(outcome.Keys);
                });

                return Ui.Stack(
                    Ui.Eyebrow("The rule"),
                    _editor,
                    Ui.Small("Groups are ORed together; conditions inside a group are ANDed. A negated "
                             + "condition compiles to a subtraction rather than a not-equals — those are "
                             + "different sets, because a host condition on a property an element does not "
                             + "have matches nothing."),
                    Ui.Actions(preview),
                    _results,
                    Alike(session),
                    Ui.Eyebrow("Saved sets"),
                    _saved);
            }

            private SetExpression Expression()
            {
                var clauses = new List<SetExpression>();

                foreach (var group in _groups)
                {
                    var parts = new List<SetExpression>();

                    foreach (var condition in group)
                    {
                        SetExpression leaf;

                        if (condition.SetReference != null)
                        {
                            // A reference row whose set has not been picked yet is a half-typed
                            // row, same as a numeric comparison with no number: skipped so the
                            // preview stays usable while the rule is being written.
                            if (condition.SetReference.Trim().Length == 0) continue;

                            leaf = SetExpression.InSet(condition.SetReference, condition.SetReference);
                        }
                        else
                        {
                            if (condition.Category.Trim().Length == 0) continue;

                            try
                            {
                                leaf = SetExpression.Where(new SetCondition(
                                    condition.Category.Trim(),
                                    condition.Property.Trim().Length == 0 ? null : condition.Property.Trim(),
                                    condition.Operator,
                                    NeedsValue(condition.Operator) ? condition.Value : null));
                            }
                            catch (ArgumentException)
                            {
                                // A half-typed row — a numeric comparison with no number in it yet.
                                // Skipped rather than throwing, so the preview stays usable while
                                // the rule is being written.
                                continue;
                            }
                        }

                        parts.Add(condition.Negated ? SetExpression.Not(leaf) : leaf);
                    }

                    if (parts.Count > 0) clauses.Add(SetExpression.And(parts.ToArray()));
                }

                return clauses.Count == 0 ? SetExpression.Nothing : SetExpression.Or(clauses.ToArray());
            }

            private static bool NeedsValue(SetOperator op) =>
                op != SetOperator.Defined && op != SetOperator.HasCategory;

            private void Redraw()
            {
                _editor.Children.Clear();

                for (var g = 0; g < _groups.Count; g++)
                {
                    var group = _groups[g];

                    if (g > 0) _editor.Children.Add(Ui.Line("or", 0.6, true));

                    foreach (var condition in group.ToList())
                        _editor.Children.Add(Row(group, condition));

                    // Two doors into a group, because the tool's stated job is properties AND other
                    // sets — and until now only Load could produce a set-reference row, so the
                    // second half of the job had no way in from the screen.
                    var add = Ui.Quiet("+ and...", () => { group.Add(new Condition()); Redraw(); });

                    var inSet = Ui.Quiet("+ and in a set...", () =>
                    {
                        group.Add(new Condition { SetReference = string.Empty });
                        Redraw();
                    });

                    _editor.Children.Add(Ui.Across(add, inSet));
                }

                _editor.Children.Add(Ui.Across(
                    Ui.Quiet("+ Add an OR group", () => { _groups.Add(new List<Condition>()); Redraw(); })));
            }

            private UIElement Row(List<Condition> group, Condition condition)
            {
                var row = new WrapPanel { Margin = new Thickness(0, 2, 0, 2) };

                row.Children.Add(Ui.Check("not", condition.Negated, v => condition.Negated = v));

                if (condition.SetReference != null)
                {
                    // A set-reference row used to render as a property row with its defaults on
                    // show, so a loaded rule that meant "in Ductwork" read as "Element.Category".
                    // It draws as what it is: membership of a set the document already has.
                    row.Children.Add(Ui.Line("in the set", 0.85));
                    row.Children.Add(Pickers.Set(condition.SetReference,
                                                 v => condition.SetReference = v, 220));
                }
                else
                {
                    // The tab and property come out of the model rather than out of memory — the
                    // exact spelling is the difference between a set and an empty set. The value
                    // stays typed: it is often a fragment (Contains "duct") no scan would offer.
                    row.Children.Add(Pickers.Tab(condition.Category, v => condition.Category = v, 110));
                    row.Children.Add(Pickers.Property(condition.Property, v => condition.Property = v, 110));

                    row.Children.Add(Ui.Choice(
                        Enum.GetNames(typeof(SetOperator)),
                        condition.Operator.ToString(),
                        v => { if (Enum.TryParse<SetOperator>(v, out var op)) condition.Operator = op; },
                        150));

                    row.Children.Add(Ui.Text(condition.Value, v => condition.Value = v, Ui.Wide.Word));
                }

                row.Children.Add(Ui.Icon(Glyphs.Close, "Remove this condition",
                                         () => { group.Remove(condition); Redraw(); }));

                foreach (var child in row.Children.OfType<FrameworkElement>())
                    child.Margin = new Thickness(0, 0, 5, 0);

                return row;
            }

            /// <summary>
            /// Everything like the one that is selected.
            ///
            /// The question people ask a model, and the one that sends them into the search dialog
            /// to rebuild by hand what they already have in front of them. The element carries
            /// thirty properties; they want the four that matter and everything matching those.
            /// </summary>
            private UIElement Alike(Session session)
            {
                var facets = Ui.Stack();
                var found = Ui.Stack();
                var ticks = new List<(Facet Facet, CheckBox Box)>();

                var read = Ui.Runner("Read what is selected", facets, primary: false, work: job =>
                {
                    ticks.Clear();

                    IModelItem? picked = null;

                    foreach (var item in session.Model.Traverse(TraversalScope.CurrentSelection))
                    {
                        picked = item;
                        break;
                    }

                    if (picked == null)
                    {
                        facets.Children.Add(Ui.Empty("Nothing is selected.",
                            "Pick one element in the model and read it."));
                        return;
                    }

                    facets.Children.Add(Ui.Line(picked.DisplayName, 1, true));

                    foreach (var facet in Similarity.Facets(picked.Properties()))
                    {
                        var box = Ui.Check(facet.Name + " = " + (facet.Value ?? "(blank)"),
                                           facet.Suggested, null);

                        ticks.Add((facet, box));
                        facets.Children.Add(box);
                    }

                    facets.Children.Add(Ui.Small("Ticked is what has to match. What a thing IS starts "
                                                 + "ticked; what says WHICH one it is does not, because "
                                                 + "matching on that finds only the one you picked."));
                });

                var select = Ui.Runner("Select everything like it", found, primary: false, work: job =>
                {
                    var chosen = ticks.Where(t => t.Box.IsChecked == true).Select(t => t.Facet).ToList();

                    if (chosen.Count == 0)
                    {
                        found.Children.Add(Ui.Note("Nothing is ticked, so nothing would be found."));
                        return;
                    }

                    found.Children.Add(Ui.Line(Similarity.Explain(chosen), 0.85));

                    job.Say("Searching...");
                    var outcome = session.Search.Run(DnfCompiler.Compile(Similarity.Like(chosen)));

                    if (outcome.Count == 0)
                    {
                        found.Children.Add(Ui.Empty("Nothing matched.",
                            "Untick the narrowest of them and try again."));
                        return;
                    }

                    session.Model.Select(outcome.Keys);

                    found.Children.Add(Ui.Line("Selected " + Ui.Count(outcome.Count, "element") + ".", 1, true));
                    found.Children.Add(Ui.Small("Name it and save it to the project if it is worth keeping."));

                    session.Record(ActivityKind.Regroup,
                        "selected " + Ui.Count(outcome.Count, "element") + " like the one picked");
                });

                return Ui.Stack(
                    Ui.Eyebrow("Everything like this one"),
                    Ui.Actions(read),
                    facets,
                    Ui.Actions(select),
                    found);
            }

            private void RedrawSaved(Session session)
            {
                _saved.Children.Clear();

                var library = SetLibrary.FromJson(session.Store.Section(ProjectStore.SetsSection)["items"]);

                if (library.Sets.Count == 0)
                {
                    _saved.Children.Add(Ui.Empty("None saved yet.",
                        "Sets you save here are stored in the project file beside the model, not in your "
                        + "own profile, so whoever opens the job next has them too."));
                    return;
                }

                var rows = library.Sets
                    .Select(s => new TableRow(s, s.Name, s.Expression.Describe()))
                    .ToList();

                var table = Ui.Table(rows, ("Set", 160), ("Rule", 0)).OnPick(item =>
                {
                    if (item is SavedSet set) Load(set);
                });

                _saved.Children.Add(table);

                // Clicking a row still opens it in the builder, which is the common act. The verbs
                // are for the rest: a set nobody wants any more used to be a row you could only
                // load, and the way to be rid of it was to edit the project file.
                _saved.Children.Add(Ui.Picking(table,
                    new Ui.OnPicked("Copy {n}",
                        (picked, say) => Ui.Copy(picked.OfType<SavedSet>()
                                                     .Select(set => set.Name + "\t" + set.Expression.Describe()),
                                                 say, "set")),
                    new Ui.OnPicked("Delete {n}", (picked, say) =>
                    {
                        say.Children.Clear();

                        var going = picked.OfType<SavedSet>().ToList();

                        if (going.Count == 0) return;

                        say.Children.Add(Ui.Danger("Yes, delete " + Ui.Count(going.Count, "set"), () =>
                        {
                            var held = SetLibrary.FromJson(
                                session.Store.Section(ProjectStore.SetsSection)["items"]);

                            foreach (var set in going) held.Remove(set.Id);

                            session.Store.Section(ProjectStore.SetsSection).Set("items", held.ToJson());

                            RedrawSaved(session);

                            _saved.Children.Add(session.Store.Save()
                                ? Ui.Done("Deleted " + Ui.Count(going.Count, "set") + ".")
                                : Ui.Problem(session.Store.LastSaveProblem
                                             ?? "The project file could not be written."));
                        }));
                    }, danger: true)));
            }

            private void Load(SavedSet set)
            {
                _name.Text = set.Name;
                _groups.Clear();

                foreach (var clause in Clauses(set.Expression))
                {
                    var group = new List<Condition>();

                    foreach (var part in Parts(clause))
                    {
                        var negated = part is NotExpression;
                        var inner = negated ? ((NotExpression)part).Inner : part;

                        if (inner is ConditionExpression c)
                            group.Add(new Condition
                            {
                                Negated = negated,
                                Category = c.Condition.Category,
                                Property = c.Condition.Property ?? string.Empty,
                                Operator = c.Condition.Operator,
                                Value = c.Condition.Value ?? string.Empty,
                            });
                        else if (inner is SetReferenceExpression r)
                            group.Add(new Condition { Negated = negated, SetReference = r.SetId });
                    }

                    _groups.Add(group);
                }

                if (_groups.Count == 0) _groups.Add(new List<Condition>());

                Redraw();
            }

            private static IEnumerable<SetExpression> Clauses(SetExpression expression) =>
                expression is OrExpression union ? union.Parts : new[] { expression };

            private static IEnumerable<SetExpression> Parts(SetExpression expression) =>
                expression is AndExpression all ? all.Parts : new[] { expression };
        }
    }
}
