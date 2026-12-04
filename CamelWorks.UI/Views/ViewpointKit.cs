using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows;
using System;
using CamelWorks.Core.Abstractions;
using CamelWorks.Core.Identity;
using CamelWorks.Core.Project;
using CamelWorks.Core.Report;
using CamelWorks.Nav;

namespace CamelWorks.UI.Views
{
    /// <summary>
    /// View Manager: bulk operations on saved viewpoints.
    ///
    /// Built to the approved "Viewpoints redesigned" board. The left card lists the viewpoints
    /// under their folders, each with a tick. The right card lists what can be done: five changes
    /// to the ticked viewpoints and three ways to create new ones. The bar at the foot runs the
    /// chosen one and says what it acts on.
    /// </summary>
    public static class ViewpointKit
    {
        /// <summary>The Viewpoints tab.</summary>
        public static UIElement Viewpoints() => new ViewpointsScreen().Build();

        /// <summary>One entry in the "What to do" card.</summary>
        private sealed class KitAction
        {
            internal KitAction(string id, string glyph, string name, string what, bool creates)
            {
                Id = id;
                Glyph = glyph;
                Name = name;
                What = what;
                Creates = creates;
            }

            internal string Id { get; }

            internal string Glyph { get; }

            internal string Name { get; }

            internal string What { get; }

            /// <summary>True for the actions that make new viewpoints rather than change ticked ones.</summary>
            internal bool Creates { get; }
        }

        /// <summary>A folder heading in the viewpoint list, with the viewpoints under it.</summary>
        private sealed class FolderItem
        {
            internal FolderItem(string name, List<ViewItem> views)
            {
                Name = name;
                Views = views;
            }

            internal string Name { get; }

            internal List<ViewItem> Views { get; }
        }

        /// <summary>A viewpoint in the list, as an object so the list can redraw its row by identity.</summary>
        private sealed class ViewItem
        {
            internal ViewItem(SavedView view) => View = view;

            internal SavedView View { get; }

            internal FolderItem? Folder { get; set; }
        }

        /// <summary>A line in place of the list: nothing saved, or nothing matching.</summary>
        private sealed class NoteItem
        {
            internal NoteItem(string text) => Text = text;

            internal string Text { get; }
        }

        private sealed class ViewpointsScreen
        {
            private static readonly KitAction[] Changes =
            {
                new KitAction("rename", Glyphs.Pencil, "Rename", "From a template, numbered in list order.", false),
                new KitAction("folder", Glyphs.Folder, "Move to folder", "Moves the ticked viewpoints into one folder.", false),
                new KitAction("render", Glyphs.Camera, "Render to images", "One image per viewpoint, into a chosen folder.", false),
                new KitAction("overrides", Glyphs.Theme, "Copy appearance", "Copies one viewpoint's overrides to the others.", false),
                new KitAction("delete", Glyphs.Bin, "Delete", "Ticked viewpoints only.", false),
            };

            private static readonly KitAction[] Makes =
            {
                new KitAction("save", Glyphs.Save, "Save current view", "Saves the current camera and appearance.", true),
                new KitAction("element", Glyphs.Boxed, "One per element", "Framed from a chosen direction.", true),
                new KitAction("issue", Glyphs.Issue, "One per clash issue", "One per group on the clash board.", true),
            };

            private static readonly string[] Sizes = { "1280 x 720", "1920 x 1080", "2560 x 1440" };

            private readonly ContentControl _host = new ContentControl();
            private readonly List<SavedView> _views = new List<SavedView>();
            private readonly HashSet<string> _ticked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            private Session? _session;
            private string _at = "rename";
            private string _needle = string.Empty;

            /// <summary>The viewpoint last selected in the list, which is the one applied.</summary>
            private string? _current;

            // What each action's options hold, kept across redraws so a choice is not lost.
            private string _renamePattern = "{n} {name}";
            private string _folderInto = "Coordination";
            private string _renderInto = string.Empty;
            private string _renderSize = "1920 x 1080";
            private string? _copyFrom;
            private string _saveName = string.Empty;
            private string _saveFolder = string.Empty;
            private string _issueFolder = "Coordination";
            private string _issuePattern = "{n}. {group}";
            private readonly ViewpointRecipe _recipe = new ViewpointRecipe();

            /// <summary>Where the chosen action reports. Replaced each time the page is drawn.</summary>
            private StackPanel _said = new StackPanel();

            /// <summary>A line for the page to show when it is next drawn.</summary>
            private UIElement? _carried;

            /// <summary>
            /// The viewpoint list. Only the rows on screen are built, and a tick or a click redraws
            /// the rows it changes. Building every row on every click was most of the delay here.
            /// </summary>
            private BoardList? _list;
            private Border? _actionsHost;

            /// <summary>The width of the actions card, as last dragged.</summary>
            private double _actionsWidth = 400;

            /// <summary>Folders folded shut in the list.</summary>
            private readonly HashSet<string> _folded = new HashSet<string>(StringComparer.Ordinal);
            private Border? _tickedPill;
            private Border? _bar;

            internal UIElement Build()
            {
                var session = Host.Current;

                if (session == null)
                    return Ui.Stack(Ui.Empty("No model is open.", Host.NoModel));

                _session = session;
                _renderInto = SuggestedRenderFolder(session);
                Reload(session);
                Draw();

                return _host;
            }

            private void Reload(Session session)
            {
                _views.Clear();
                _views.AddRange(session.Viewpoints.All());

                var ids = new HashSet<string>(_views.Select(v => v.Id), StringComparer.OrdinalIgnoreCase);
                _ticked.RemoveWhere(id => !ids.Contains(id));

                if (_current != null && !ids.Contains(_current)) _current = null;

                if (_copyFrom != null && !ids.Contains(_copyFrom)) _copyFrom = null;
                if (_copyFrom == null && _views.Count > 0) _copyFrom = _views[0].Id;

                if (_saveName.Length == 0 || _views.Any(v => string.Equals(v.Name, _saveName, StringComparison.Ordinal)))
                    _saveName = "View " + (_views.Count + 1).ToString(CultureInfo.InvariantCulture);
            }

            private void Draw()
            {
                if (_session == null) return;

                _said = new StackPanel();

                if (_carried != null)
                {
                    _said.Children.Add(Ui.Loose(_carried));
                    _carried = null;
                }

                _host.Content = Page(_session);
            }

            private void Carry(UIElement line) => _carried = line;

            /// <summary>After a change to the document: read it again and redraw, keeping what was said.</summary>
            private void Refresh(Session session)
            {
                Reload(session);

                if (_said.Children.Count > 0)
                {
                    var kept = _said.Children.Cast<UIElement>().ToList();
                    _said.Children.Clear();
                    Carry(Ui.Stack(kept.ToArray()));
                }

                Draw();
            }

            private UIElement Page(Session session)
            {
                var root = SceneKit.KitLook.Rows(SceneKit.KitLook.Auto, SceneKit.KitLook.Fill, SceneKit.KitLook.Auto);
                root.Margin = new Thickness(16);

                // The gap between the two cards can be dragged; the width is kept across redraws.
                var cards = SceneKit.KitLook.Columns(SceneKit.KitLook.Fill, SceneKit.KitLook.Px(12),
                                                     SceneKit.KitLook.Px(_actionsWidth));
                cards.ColumnDefinitions[0].MinWidth = 360;
                cards.ColumnDefinitions[2].MinWidth = 300;

                var split = new GridSplitter
                {
                    Width = 12,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Stretch,
                    ResizeDirection = GridResizeDirection.Columns,
                    ResizeBehavior = GridResizeBehavior.PreviousAndNext,
                    Background = System.Windows.Media.Brushes.Transparent,
                    Focusable = false,
                };
                split.DragCompleted += (_, __) => _actionsWidth = cards.ColumnDefinitions[2].ActualWidth;
                cards.Children.Add(SceneKit.KitLook.At(split, 0, 1));
                cards.Children.Add(SceneKit.KitLook.At(ViewpointsCard(session), 0, 0));
                _actionsHost = new Border { Child = ActionsCard(session) };
                cards.Children.Add(SceneKit.KitLook.At(_actionsHost, 0, 2));
                root.Children.Add(SceneKit.KitLook.At(cards, 1));

                _bar = new Border { Margin = new Thickness(0, 12, 0, 0) }.Wearing("CardStyle");
                _bar.Padding = new Thickness(12, 10, 12, 10);
                RedrawBar(session);
                root.Children.Add(SceneKit.KitLook.At(_bar, 2));

                return root;
            }

            // ---------------------------------------------------------------------------------
            // Viewpoints
            // ---------------------------------------------------------------------------------

            private UIElement ViewpointsCard(Session session)
            {
                _tickedPill = SceneKit.KitLook.Pill(TickedText());

                var all = new Button { Content = "All" }.Wearing("Btn");
                all.Click += (_, __) => TickShown(true);
                var none = new Button { Content = "None" }.Wearing("Btn");
                none.Click += (_, __) => TickShown(false);
                var verbs = SceneKit.KitLook.Across(all, none);
                verbs.VerticalAlignment = VerticalAlignment.Center;

                _list = new BoardList(item => Row(session, item));

                var filter = Ui.Find("Filter by name or folder", needle =>
                {
                    _needle = (needle ?? string.Empty).Trim();
                    FillList();
                }, 280);
                filter.HorizontalAlignment = HorizontalAlignment.Stretch;
                filter.Text = _needle;

                FillList();

                var columns = RowGrid();
                columns.Margin = new Thickness(30, 8, 12, 6);
                columns.Children.Add(SceneKit.KitLook.At(SceneKit.KitLook.Caps("Viewpoint"), 0, 1));
                columns.Children.Add(SceneKit.KitLook.At(SceneKit.KitLook.Caps("Appearance"), 0, 2));

                var grid = SceneKit.KitLook.Rows(SceneKit.KitLook.Auto, SceneKit.KitLook.Auto, SceneKit.KitLook.Auto,
                                                 SceneKit.KitLook.Fill, SceneKit.KitLook.Auto);

                grid.Children.Add(SceneKit.KitLook.At(SceneKit.KitLook.Head(
                    SceneKit.KitLook.Across(SceneKit.KitLook.Caps("Viewpoints"), _tickedPill), verbs), 0));
                grid.Children.Add(SceneKit.KitLook.At(SceneKit.KitLook.Band(filter), 1));
                grid.Children.Add(SceneKit.KitLook.At(columns, 2));
                grid.Children.Add(SceneKit.KitLook.At(_list, 3));

                grid.Children.Add(SceneKit.KitLook.At(SceneKit.KitLook.Band(SceneKit.KitLook.Hint(
                    "Selecting one viewpoint applies it. Ticking several does not move the camera."),
                    ruledAbove: true), 4));

                return SceneKit.KitLook.Card(grid);
            }

            /// <summary>The shared columns of a viewpoint row and the header above the list.</summary>
            private static Grid RowGrid() =>
                SceneKit.KitLook.Columns(SceneKit.KitLook.Px(28), SceneKit.KitLook.Fill, SceneKit.KitLook.Px(130));

            private List<SavedView> Shown() =>
                _views.Where(v => _needle.Length == 0
                                  || v.Name.IndexOf(_needle, StringComparison.OrdinalIgnoreCase) >= 0
                                  || (v.Folder ?? string.Empty).IndexOf(_needle, StringComparison.OrdinalIgnoreCase) >= 0)
                      .ToList();

            private void FillList()
            {
                if (_list == null) return;

                var items = new List<object>();

                if (_views.Count == 0)
                {
                    items.Add(new NoteItem("This model has no saved viewpoints. Use Save current view to make one."));
                    _list.ItemsSource = items;
                    return;
                }

                var shown = Shown();

                if (shown.Count == 0)
                {
                    items.Add(new NoteItem("No viewpoint matches that."));
                    _list.ItemsSource = items;
                    return;
                }

                // Grouped under the folder each viewpoint is in, in the order the host lists them.
                FolderItem? folder = null;

                foreach (var view in shown)
                {
                    var name = string.IsNullOrEmpty(view.Folder) ? "No folder" : view.Folder!;

                    if (folder == null || !string.Equals(folder.Name, name, StringComparison.Ordinal))
                    {
                        folder = new FolderItem(name, new List<ViewItem>());
                        items.Add(folder);
                    }

                    var row = new ViewItem(view) { Folder = folder };
                    folder.Views.Add(row);

                    // A folded folder keeps its heading and hides its viewpoints; a filter opens
                    // every folder, so a match is never hidden inside a shut one.
                    if (_needle.Length > 0 || !_folded.Contains(name)) items.Add(row);
                }

                _list.ItemsSource = items;
            }

            private UIElement? Row(Session session, object item)
            {
                switch (item)
                {
                    case NoteItem note:
                        var text = SceneKit.KitLook.Hint(note.Text);
                        text.Margin = new Thickness(12);
                        return text;

                    case FolderItem folder:
                        return FolderRow(folder);

                    case ViewItem view:
                        return ViewRow(session, view);

                    default:
                        return null;
                }
            }

            private UIElement FolderRow(FolderItem folder)
            {
                var on = folder.Views.Count(v => _ticked.Contains(v.View.Id));
                var all = on == folder.Views.Count;

                var mark = new Button
                {
                    Width = 20,
                    Height = 20,
                    Padding = new Thickness(0),
                    FontSize = 11,
                    Content = all ? "\u2713" : string.Empty,
                }.Wearing("Btn");

                AutomationProperties.SetName(mark, (all ? "Untick everything in " : "Tick everything in ") + folder.Name);

                mark.Click += (_, __) =>
                {
                    foreach (var view in folder.Views) Tick(view.View.Id, !all);
                    Redraw(folder);
                    foreach (var view in folder.Views) Redraw(view);
                    Ticked();
                };

                var count = SceneKit.KitLook.Lbl(on.ToString(CultureInfo.InvariantCulture) + " of "
                                                 + folder.Views.Count.ToString(CultureInfo.InvariantCulture));
                count.VerticalAlignment = VerticalAlignment.Center;

                var shut = _folded.Contains(folder.Name) && _needle.Length == 0;

                var caption = SceneKit.KitLook.Caps(folder.Name);
                caption.VerticalAlignment = VerticalAlignment.Center;

                var line = SceneKit.KitLook.Columns(SceneKit.KitLook.Px(18), SceneKit.KitLook.Fill);
                line.Children.Add(SceneKit.KitLook.At(Ui.Glyph(shut ? Glyphs.Right : Glyphs.Down, 12, "Muted"), 0, 0));
                line.Children.Add(SceneKit.KitLook.At(caption, 0, 1));

                var fold = new Button
                {
                    Content = line,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(6, 2, 8, 2),
                    Margin = new Thickness(6, 0, 0, 0),
                }.Wearing("ListRow");

                AutomationProperties.SetName(fold, (shut ? "Open " : "Fold ") + folder.Name);

                fold.Click += (_, __) =>
                {
                    if (!_folded.Remove(folder.Name)) _folded.Add(folder.Name);
                    FillList();
                };

                var grid = SceneKit.KitLook.Columns(SceneKit.KitLook.Auto, SceneKit.KitLook.Fill, SceneKit.KitLook.Auto);
                grid.Children.Add(SceneKit.KitLook.At(mark, 0, 0));
                grid.Children.Add(SceneKit.KitLook.At(fold, 0, 1));
                grid.Children.Add(SceneKit.KitLook.At(count, 0, 2));

                var band = new Border
                {
                    Child = grid,
                    Padding = new Thickness(12, 7, 12, 5),
                    BorderThickness = new Thickness(0, 1, 0, 0),
                };

                band.Tint(Border.BackgroundProperty, "Card2");
                band.Tint(Border.BorderBrushProperty, "Bd");
                return band;
            }

            private UIElement ViewRow(Session session, ViewItem item)
            {
                var view = item.View;

                var tick = new CheckBox
                {
                    IsChecked = _ticked.Contains(view.Id),
                    VerticalAlignment = VerticalAlignment.Center,
                };

                AutomationProperties.SetName(tick, "Tick " + view.Name);

                tick.Click += (_, __) =>
                {
                    Tick(view.Id, tick.IsChecked == true);
                    Redraw(item);
                    if (item.Folder != null) Redraw(item.Folder);
                    Ticked();
                };

                var name = new Button
                {
                    Content = SceneKit.KitLook.Body(view.Name),
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Padding = new Thickness(0, 2, 6, 2),
                }.Wearing("ListRow");

                AutomationProperties.SetName(name, "Apply " + view.Name);

                name.Click += (_, __) =>
                {
                    if (!session.Viewpoints.Apply(view.Id))
                    {
                        _said.Children.Clear();
                        _said.Children.Add(Ui.Problem(session.Viewpoints.LastProblem
                                                      ?? "Navisworks would not apply that viewpoint."));
                        return;
                    }

                    var was = _current;
                    _current = view.Id;

                    if (_list == null) return;

                    foreach (var other in _list.Items)
                        if (other is ViewItem row && (row.View.Id == was || row.View.Id == view.Id)) Redraw(row);
                };

                var appearance = SceneKit.KitLook.Lbl(Appearance(view));
                appearance.VerticalAlignment = VerticalAlignment.Center;

                var grid = RowGrid();
                grid.Children.Add(SceneKit.KitLook.At(tick, 0, 0));
                grid.Children.Add(SceneKit.KitLook.At(name, 0, 1));
                grid.Children.Add(SceneKit.KitLook.At(appearance, 0, 2));

                var frame = new Border
                {
                    Child = grid,
                    Padding = new Thickness(27, 3, 12, 3),
                    BorderThickness = new Thickness(3, 1, 0, 0),
                };

                // Ticked rows are washed; the applied one also carries the accent rule.
                if (_ticked.Contains(view.Id)) frame.Tint(Border.BackgroundProperty, "AccentWash");
                if (string.Equals(view.Id, _current, StringComparison.OrdinalIgnoreCase))
                    frame.Tint(Border.BorderBrushProperty, "Accent");

                return frame;
            }

            private void Redraw(object item) => _list?.Redraw(item);

            private static string Appearance(SavedView view)
            {
                if (view.HasOverrides && view.HasRedlines) return "carries overrides, redlines";
                if (view.HasOverrides) return "carries overrides";
                return view.HasRedlines ? "has redlines" : string.Empty;
            }

            private void Tick(string id, bool on)
            {
                if (on) _ticked.Add(id);
                else _ticked.Remove(id);
            }

            /// <summary>Tick or untick everything the filter shows.</summary>
            private void TickShown(bool on)
            {
                foreach (var view in Shown()) Tick(view.Id, on);

                // Rows not on screen are drawn from the ticks when they are scrolled to, so only
                // the ones on screen need drawing again.
                _list?.Items.Refresh();
                Ticked();
            }

            /// <summary>After ticks change: the pill and the bar.</summary>
            private void Ticked()
            {
                if (_tickedPill?.Child is TextBlock text) text.Text = TickedText();

                if (_session != null) RedrawBar(_session);
            }

            private string TickedText() =>
                _ticked.Count.ToString(CultureInfo.InvariantCulture) + " of "
                + _views.Count.ToString(CultureInfo.InvariantCulture) + " ticked";

            /// <summary>The ticked viewpoints, in list order.</summary>
            private List<SavedView> TickedViews() => _views.Where(v => _ticked.Contains(v.Id)).ToList();

            // ---------------------------------------------------------------------------------
            // What to do
            // ---------------------------------------------------------------------------------

            private KitAction Chosen() => Changes.Concat(Makes).First(a => a.Id == _at);

            private UIElement ActionsCard(Session session)
            {
                var body = new StackPanel();

                var changes = SceneKit.KitLook.Caps("Change ticked viewpoints");
                changes.Margin = new Thickness(12, 10, 12, 2);
                body.Children.Add(changes);
                foreach (var action in Changes) body.Children.Add(ActionRow(session, action));

                var makes = SceneKit.KitLook.Caps("Create viewpoints");
                var makesBand = new Border
                {
                    Child = makes,
                    Padding = new Thickness(12, 10, 12, 2),
                    BorderThickness = new Thickness(0, 1, 0, 0),
                    Margin = new Thickness(0, 6, 0, 0),
                };
                makesBand.Tint(Border.BorderBrushProperty, "Bd");
                body.Children.Add(makesBand);
                foreach (var action in Makes) body.Children.Add(ActionRow(session, action));

                var grid = SceneKit.KitLook.Rows(SceneKit.KitLook.Auto, SceneKit.KitLook.Fill);
                grid.Children.Add(SceneKit.KitLook.At(SceneKit.KitLook.Head(SceneKit.KitLook.Caps("What to do"), null), 0));
                grid.Children.Add(SceneKit.KitLook.At(new ScrollViewer
                {
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Content = body,
                }, 1));

                return SceneKit.KitLook.Card(grid);
            }

            private UIElement ActionRow(Session session, KitAction action)
            {
                var on = action.Id == _at;

                var glyph = Ui.Glyph(action.Glyph, 16, "Muted");
                glyph.VerticalAlignment = VerticalAlignment.Top;
                glyph.Margin = new Thickness(0, 2, 0, 0);

                var name = SceneKit.KitLook.Body(action.Name);
                var what = SceneKit.KitLook.Hint(action.What);

                var grid = SceneKit.KitLook.Columns(SceneKit.KitLook.Px(28), SceneKit.KitLook.Fill);
                grid.Children.Add(SceneKit.KitLook.At(glyph, 0, 0));
                grid.Children.Add(SceneKit.KitLook.At(Ui.Stack(name, what), 0, 1));

                var button = new Button
                {
                    Content = grid,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(9, 8, 12, 8),
                }.Wearing("ListRow");

                AutomationProperties.SetName(button, action.Name);

                button.Click += (_, __) =>
                {
                    if (_at == action.Id) return;
                    _at = action.Id;

                    // Only the actions card and the bar change; the viewpoint list stays as it is.
                    if (_actionsHost == null)
                    {
                        Draw();
                        return;
                    }

                    _said = new StackPanel();
                    _actionsHost.Child = ActionsCard(session);
                    RedrawBar(session);
                };

                var frame = new Border { Child = button, BorderThickness = new Thickness(3, 0, 0, 0) };

                if (!on) return frame;

                frame.Tint(Border.BackgroundProperty, "AccentWash");
                frame.Tint(Border.BorderBrushProperty, "Accent");

                var options = Options(session, action);
                options.Margin = new Thickness(40, 0, 12, 12);

                var said = new Border { Child = _said, Margin = new Thickness(40, 0, 12, 8) };

                return Ui.Stack(frame, options, said);
            }

            /// <summary>The inputs the chosen action takes, under its entry.</summary>
            private StackPanel Options(Session session, KitAction action)
            {
                var stack = new StackPanel();

                void Add(UIElement element)
                {
                    if (element is FrameworkElement framed && stack.Children.Count > 0)
                        framed.Margin = new Thickness(0, 8, 0, 0);
                    stack.Children.Add(element);
                }

                switch (action.Id)
                {
                    case "rename":
                        Add(Field("Name them", Ui.Text(_renamePattern, text => _renamePattern = text, Ui.Wide.Name),
                                  "{n} is the number; {name} is the existing name."));
                        break;

                    case "folder":
                        Add(Field("Folder", Ui.Text(_folderInto, text => _folderInto = text, Ui.Wide.Name),
                                  "Made if it does not exist. Leave empty to move them to the top level."));
                        break;

                    case "render":
                        var into = Ui.Text(_renderInto, text => _renderInto = text, Ui.Wide.Name);
                        Add(Ui.PathField("Into folder", into, PathKind.Folder));
                        Add(Field("Size", Ui.Choice(Sizes, _renderSize, pick => _renderSize = pick, 140), null));
                        Add(SceneKit.KitLook.Hint("The camera returns to where it was when the run finishes."));
                        break;

                    case "overrides":
                        if (_views.Count == 0)
                        {
                            Add(SceneKit.KitLook.Hint("There are no saved viewpoints to copy from."));
                            break;
                        }

                        var names = _views.Select(v => v.ToString()).ToList();
                        var from = _views.FirstOrDefault(v => string.Equals(v.Id, _copyFrom, StringComparison.OrdinalIgnoreCase));
                        var source = Ui.Choice(names, string.IsNullOrEmpty(from.Id) ? names[0] : from.ToString(), pick =>
                        {
                            var hit = _views.FirstOrDefault(v => string.Equals(v.ToString(), pick, StringComparison.Ordinal));
                            if (!string.IsNullOrEmpty(hit.Id)) _copyFrom = hit.Id;
                        }, Ui.Wide.Name);
                        Add(Field("Copy from", source, null));
                        Add(SceneKit.KitLook.Hint("Navisworks replaces a viewpoint's redlines when it rewrites "
                                                  + "its overrides, so redlines on the ticked viewpoints are lost. "
                                                  + "Name, folder and camera are not changed."));
                        break;

                    case "delete":
                        Add(SceneKit.KitLook.Hint("Asks before deleting. Undo does not restore deleted viewpoints."));
                        break;

                    case "save":
                        Add(Field("Name", Ui.Text(_saveName, text => _saveName = text, Ui.Wide.Name), null));
                        Add(Field("Folder", Ui.Text(_saveFolder, text => _saveFolder = text, Ui.Wide.Name),
                                  "Leave empty for the top level."));
                        break;

                    case "element":
                        Add(Field("Name them", Ui.Text(_recipe.Pattern, text => _recipe.Pattern = text, Ui.Wide.Name),
                                  "{n} is the number; {name} is the element's own name."));
                        Add(Field("Look from", Ui.Choice(Enum.GetNames(typeof(ViewFrom)), _recipe.From.ToString(),
                            pick => { if (Enum.TryParse<ViewFrom>(pick, out var v)) _recipe.From = v; }, 140), null));
                        Add(Field("Room around (m)", Ui.Text(_recipe.Margin.ToString(CultureInfo.InvariantCulture), text =>
                        {
                            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var m))
                                _recipe.Margin = m;
                        }, Ui.Wide.Tight), null));
                        Add(Field("Folder", Ui.Text(_recipe.Folder ?? string.Empty, text => _recipe.Folder = text, Ui.Wide.Name),
                                  "Leave empty for the top level."));
                        Add(Ui.Check("Section box around each element", _recipe.Section, v => _recipe.Section = v));
                        Add(SceneKit.KitLook.Hint("One viewpoint for each element selected in Navisworks."));
                        break;

                    case "issue":
                        Add(Field("Folder", Ui.Text(_issueFolder, text => _issueFolder = text, Ui.Wide.Name), null));
                        Add(Field("Name them", Ui.Text(_issuePattern, text => _issuePattern = text, Ui.Wide.Name),
                                  "{n} is the number, {group} the group, {who} the party, {count} the clashes."));
                        Add(SceneKit.KitLook.Hint(CoordinateViews.LastBoard == null
                            ? "No clash board is loaded. Load one in Clash before running this."
                            : "From the board loaded in Clash."));
                        break;
                }

                return stack;
            }

            private static UIElement Field(string label, UIElement control, string? hint)
            {
                var grid = SceneKit.KitLook.Columns(SceneKit.KitLook.Px(110), SceneKit.KitLook.Fill);

                var caption = SceneKit.KitLook.Lbl(label);
                caption.VerticalAlignment = VerticalAlignment.Top;
                caption.Margin = new Thickness(0, 6, 8, 0);
                grid.Children.Add(SceneKit.KitLook.At(caption, 0, 0));

                if (control is FrameworkElement framed) framed.HorizontalAlignment = HorizontalAlignment.Stretch;

                var right = hint == null ? control : Ui.Stack(control, SceneKit.KitLook.Hint(hint));
                grid.Children.Add(SceneKit.KitLook.At(right, 0, 1));
                return grid;
            }

            // ---------------------------------------------------------------------------------
            // The bar
            // ---------------------------------------------------------------------------------

            private void RedrawBar(Session session)
            {
                if (_bar == null) return;

                var action = Chosen();
                var ticked = _ticked.Count;

                var run = Ui.RunParts(action.Name, _said, job => Run(session, action, job),
                                      primary: true, danger: action.Id == "delete",
                                      confirm: action.Id == "delete" ? ConfirmDelete : (Func<bool>?)null);

                run.Buttons.IsEnabled = action.Creates || ticked > 0;

                var target = new TextBlock
                {
                    Text = action.Creates
                        ? "Creates viewpoints"
                        : "Acts on " + ticked.ToString(CultureInfo.InvariantCulture) + " of "
                          + _views.Count.ToString(CultureInfo.InvariantCulture),
                    FontSize = 13,
                };
                target.Tint(TextBlock.ForegroundProperty, "AmberTx");

                var pill = new Border
                {
                    Child = target,
                    CornerRadius = new CornerRadius(10),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(10, 3, 10, 4),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                pill.Tint(Border.BackgroundProperty, "AmberBg");
                pill.Tint(Border.BorderBrushProperty, "AmberBd");

                var caveat = SceneKit.KitLook.Hint(action.Creates
                    ? "Existing viewpoints are not modified."
                    : ticked == 0 ? "Tick the viewpoints to act on." : string.Empty);
                caveat.VerticalAlignment = VerticalAlignment.Center;

                var row = SceneKit.KitLook.Across(run.Buttons, pill, caveat);
                foreach (FrameworkElement part in row.Children)
                    if (!ReferenceEquals(part, run.Buttons)) part.Margin = new Thickness(10, 0, 0, 0);

                _bar.Child = Ui.Stack(row, run.Progress);
            }

            private bool ConfirmDelete()
            {
                var doomed = TickedViews();
                if (doomed.Count == 0 || _bar == null) return false;

                var said = false;

                Parts.Sure(_bar,
                           "Delete " + Ui.Count(doomed.Count, "viewpoint") + ": "
                           + string.Join(", ", doomed.Take(6).Select(v => v.Name))
                           + (doomed.Count > 6 ? ", ..." : string.Empty)
                           + ". Undo does not restore them.",
                           "Delete " + Ui.Count(doomed.Count, "viewpoint"), () => said = true);

                return said;
            }

            private void Run(Session session, KitAction action, Job job)
            {
                switch (action.Id)
                {
                    case "rename": Rename(session, job); break;
                    case "folder": Refolder(session, job); break;
                    case "render": Render(session, job); break;
                    case "overrides": CopyOverrides(session, job); break;
                    case "delete": Delete(session, job); break;
                    case "save": SaveCurrent(session); break;
                    case "element": PerElement(session, job); break;
                    case "issue": PerIssue(session, job); break;
                }
            }

            // ---------------------------------------------------------------------------------
            // Changes to the ticked viewpoints
            // ---------------------------------------------------------------------------------

            private void Rename(Session session, Job job)
            {
                var views = TickedViews();
                var digits = Math.Max(2, views.Count.ToString(CultureInfo.InvariantCulture).Length);
                var renamed = new HashSet<string>(StringComparer.Ordinal);
                var done = 0;
                var refused = 0;
                var n = 1;

                foreach (var view in views)
                {
                    if (!job.Step(n - 1, views.Count, "renamed")) break;

                    var name = _renamePattern
                        .Replace("{n}", n.ToString(new string('0', digits), CultureInfo.InvariantCulture))
                        .Replace("{name}", view.Name)
                        .Replace("{folder}", view.Folder ?? string.Empty)
                        .Trim();

                    n++;

                    if (name.Length == 0 || string.Equals(name, view.Name, StringComparison.Ordinal)) continue;

                    if (session.Viewpoints.Rename(view.Id, name))
                    {
                        done++;
                        _ticked.Remove(view.Id);
                        renamed.Add((view.Folder ?? string.Empty) + "\n" + name);
                    }
                    else
                    {
                        refused++;
                    }
                }

                _said.Children.Add(Ui.Done("Renamed " + Ui.Count(done, "viewpoint") + "."));

                if (refused > 0)
                    _said.Children.Add(Ui.Problem(session.Viewpoints.LastProblem
                        ?? "Navisworks would not rename " + Ui.Count(refused, "viewpoint") + "."));

                session.Record(ActivityKind.Export, "renamed " + Ui.Count(done, "viewpoint"));

                // A viewpoint's id is its path, so a renamed one comes back with a new id. Keep it
                // ticked by finding it again under its new name.
                Reload(session);
                foreach (var view in _views)
                    if (renamed.Contains((view.Folder ?? string.Empty) + "\n" + view.Name)) _ticked.Add(view.Id);

                Refresh(session);
            }

            private void Refolder(Session session, Job job)
            {
                var wanted = _folderInto.Trim();
                var views = TickedViews();
                var moved = 0;
                var already = 0;
                var refused = 0;
                var seen = 0;

                foreach (var view in views)
                {
                    if (!job.Step(seen++, views.Count, "moved")) break;

                    if (string.Equals(view.Folder ?? string.Empty, wanted, StringComparison.OrdinalIgnoreCase))
                    {
                        already++;
                        continue;
                    }

                    var path = session.Viewpoints.MoveTo(view.Id, wanted.Length == 0 ? null : wanted);

                    if (path == null)
                    {
                        refused++;
                        continue;
                    }

                    // A viewpoint's id is its path, so a moved one keeps its tick under the new path.
                    moved++;
                    _ticked.Remove(view.Id);
                    _ticked.Add(path);
                }

                _said.Children.Add(Ui.Done("Moved " + Ui.Count(moved, "viewpoint")
                    + (wanted.Length == 0 ? " to the top level." : " into \"" + wanted + "\".")));

                if (already > 0)
                    _said.Children.Add(Ui.Note(Ui.Count(already, "viewpoint") + " were already in that folder."));

                if (refused > 0)
                    _said.Children.Add(Ui.Problem(Ui.Count(refused, "viewpoint")
                        + " could not be moved and are still in their old folder."));

                session.Record(ActivityKind.Export, "filed " + Ui.Count(moved, "viewpoint"));
                Refresh(session);
            }

            private void Render(Session session, Job job)
            {
                var views = TickedViews();
                var folder = _renderInto.Trim();

                if (folder.Length == 0) folder = SuggestedRenderFolder(session);

                try { Directory.CreateDirectory(folder); }
                catch (Exception e)
                {
                    _said.Children.Add(Ui.Problem("Could not create that folder: " + Ui.Describe(e)));
                    return;
                }

                var (width, height) = Size(_renderSize);
                var written = 0;
                var blank = 0;
                var failed = new List<string>();
                var n = 1;

                using (session.View.BorrowCamera())
                {
                    foreach (var view in views)
                    {
                        if (!job.Step(n - 1, views.Count, "rendered")) break;

                        job.Say("Rendering " + view.Name + "...");

                        try
                        {
                            session.Viewpoints.Apply(view.Id);

                            var png = session.View.Capture(width, height);

                            if (png == null || png.Length == 0)
                            {
                                blank++;
                            }
                            else
                            {
                                var file = n.ToString("000", CultureInfo.InvariantCulture)
                                           + " - " + Deliverable.Safe(view.Name) + ".png";
                                File.WriteAllBytes(Path.Combine(folder, file), png);
                                written++;
                            }
                        }
                        catch (Exception e)
                        {
                            failed.Add(view.Name + ": " + Ui.Describe(e));
                        }

                        n++;
                    }
                }

                _said.Children.Add(Ui.Done("Wrote " + Ui.Count(written, "image") + " to " + folder + "."));

                if (blank > 0)
                    _said.Children.Add(Ui.Note(Ui.Count(blank, "viewpoint") + " produced no image, so no file "
                        + "was written for them. Off-screen rendering is not available in every configuration."));

                foreach (var problem in failed.Take(6)) _said.Children.Add(Ui.Problem(problem));

                session.Record(ActivityKind.Export, "rendered " + Ui.Count(written, "viewpoint"));
            }

            private void CopyOverrides(Session session, Job job)
            {
                var from = _views.FirstOrDefault(v => string.Equals(v.Id, _copyFrom, StringComparison.OrdinalIgnoreCase));

                if (string.IsNullOrEmpty(from.Id))
                {
                    _said.Children.Add(Ui.Problem("Choose the viewpoint to copy from."));
                    return;
                }

                var targets = TickedViews()
                    .Where(v => !string.Equals(v.Id, from.Id, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (targets.Count == 0)
                {
                    _said.Children.Add(Ui.Note("The only ticked viewpoint is the one being copied from."));
                    return;
                }

                var done = 0;
                var refused = 0;
                var seen = 0;

                using (session.View.BorrowCamera())
                {
                    foreach (var target in targets)
                    {
                        if (!job.Step(seen++, targets.Count, "copied")) break;

                        if (session.Viewpoints.CopyOverrides(from.Id, target.Id)) done++;
                        else refused++;
                    }
                }

                _said.Children.Add(Ui.Done("Copied the appearance of \"" + from.Name + "\" to "
                                           + Ui.Count(done, "viewpoint") + "."));

                if (refused > 0)
                    _said.Children.Add(Ui.Problem(Ui.Count(refused, "viewpoint")
                        + " were not changed because Navisworks would not rewrite them."));

                session.Record(ActivityKind.Export, "copied viewpoint overrides onto " + Ui.Count(done, "viewpoint"));
                Refresh(session);
            }

            private void Delete(Session session, Job job)
            {
                var doomed = TickedViews();
                var gone = 0;
                var seen = 0;

                foreach (var view in doomed)
                {
                    if (!job.Step(seen++, doomed.Count, "deleted")) break;
                    if (session.Viewpoints.Delete(view.Id)) gone++;
                }

                _said.Children.Add(Ui.Done("Deleted " + Ui.Count(gone, "viewpoint") + "."));

                if (gone < doomed.Count)
                    _said.Children.Add(Ui.Problem(session.Viewpoints.LastProblem
                        ?? "Navisworks would not delete " + Ui.Count(doomed.Count - gone, "viewpoint") + "."));

                session.Record(ActivityKind.Export, "deleted " + Ui.Count(gone, "viewpoint"));
                Refresh(session);
            }

            // ---------------------------------------------------------------------------------
            // New viewpoints
            // ---------------------------------------------------------------------------------

            private void SaveCurrent(Session session)
            {
                var name = _saveName.Trim();
                if (name.Length == 0) name = "View " + (_views.Count + 1).ToString(CultureInfo.InvariantCulture);

                var folder = _saveFolder.Trim();
                var view = session.Viewpoints.SaveCurrent(name, folder.Length == 0 ? null : folder);

                if (view == null)
                {
                    _said.Children.Add(Ui.Problem(session.Viewpoints.LastProblem
                                                  ?? "Navisworks would not save the viewpoint."));
                    return;
                }

                _said.Children.Add(Ui.Done("Saved \"" + view.Value.Name + "\"."));
                _saveName = string.Empty;
                Refresh(session);
            }

            private void PerElement(Session session, Job job)
            {
                var picked = new List<KeyValuePair<ElementKey, string?>>();
                var bounds = new Dictionary<ElementKey, BoundingBox>();
                var read = 0;

                foreach (var item in session.Model.Traverse(TraversalScope.CurrentSelection))
                {
                    if (!job.Step(read++, "elements read")) return;
                    if (!item.HasGeometry) continue;

                    picked.Add(new KeyValuePair<ElementKey, string?>(item.Key, item.DisplayName));
                    bounds[item.Key] = item.Bounds;
                }

                // Framing goes through the keys, so any index they need is built here, inside the
                // job with its progress and Stop, rather than one element at a time below.
                Ui.Ready(job, picked.Select(p => p.Key));

                if (picked.Count == 0)
                {
                    _said.Children.Add(Ui.Problem("Nothing with geometry is selected in Navisworks."));
                    return;
                }

                var plan = ViewpointPlanner.Plan(picked, _recipe, _views.Select(v => v.Name).ToList());

                foreach (var why in plan.Skipped.Take(5)) _said.Children.Add(Ui.Note(why));

                if (plan.IsEmpty)
                {
                    _said.Children.Add(Ui.Note(plan.Explain()));
                    return;
                }

                var made = 0;
                var refused = 0;
                var seen = 0;

                using (session.View.BorrowCamera())
                {
                    foreach (var view in plan.Views)
                    {
                        if (!job.Step(seen++, plan.Views.Count, "viewpoints made")) break;
                        if (!bounds.TryGetValue(view.Key, out var box)) continue;

                        if (_recipe.From == ViewFrom.Above) session.View.LookDown(box);
                        else session.View.ZoomTo(new[] { view.Key }, _recipe.Margin);

                        if (_recipe.Section) session.View.SetSectionBox(box, _recipe.SectionOffset);

                        var into = string.IsNullOrWhiteSpace(_recipe.Folder) ? null : _recipe.Folder!.Trim();

                        if (session.Viewpoints.SaveCurrent(view.Name, into) == null) refused++;
                        else made++;
                    }

                    if (_recipe.Section) session.View.SetSectionBoxEnabled(false);
                }

                _said.Children.Add(Ui.Done("Made " + Ui.Count(made, "viewpoint") + "."));

                if (refused > 0)
                    _said.Children.Add(Ui.Problem(session.Viewpoints.LastProblem
                        ?? "Navisworks would not save " + Ui.Count(refused, "viewpoint") + "."));

                session.Record(ActivityKind.Regroup, "made " + Ui.Count(made, "viewpoint") + " from the selection");
                Refresh(session);
            }

            private void PerIssue(Session session, Job job)
            {
                var board = CoordinateViews.LastBoard;

                if (board == null)
                {
                    _said.Children.Add(CoordinateViews.LoadHere("These viewpoints are made from the clash "
                        + "board's groups, so a board has to be loaded first."));
                    return;
                }

                var into = _issueFolder.Trim();
                var made = 0;
                var empty = 0;
                var refused = 0;
                var n = 1;

                using (session.View.BorrowCamera())
                {
                    foreach (var group in board.Groups)
                    {
                        if (!job.Step(n - 1, board.Groups.Count, "viewpoints saved")) break;

                        var points = group.Items.Select(i => (i.X, i.Y, i.Z)).ToList();

                        if (points.Count == 0) { empty++; n++; continue; }

                        job.Say("Framing " + group.Name + "...");
                        session.View.FrameBox(CoordinateViews.BoxOf(points));

                        var name = _issuePattern
                            .Replace("{n}", n.ToString("00", CultureInfo.InvariantCulture))
                            .Replace("{group}", group.Name)
                            .Replace("{who}", group.AssignedTo ?? "unassigned")
                            .Replace("{count}", group.Items.Count.ToString(CultureInfo.InvariantCulture));

                        if (session.Viewpoints.SaveCurrent(name, into.Length == 0 ? null : into) == null) refused++;
                        else made++;

                        n++;
                    }
                }

                _said.Children.Add(Ui.Done("Saved " + Ui.Count(made, "viewpoint")
                    + (into.Length == 0 ? "." : " into \"" + into + "\".")));

                if (refused > 0)
                    _said.Children.Add(Ui.Problem(session.Viewpoints.LastProblem
                        ?? "Navisworks would not save " + Ui.Count(refused, "viewpoint") + "."));

                if (empty > 0)
                    _said.Children.Add(Ui.Note(Ui.Count(empty, "group")
                        + " had no positioned results, so no viewpoint was made for them."));

                session.Record(ActivityKind.Export, "saved " + Ui.Count(made, "viewpoint") + " from the clash board");
                Refresh(session);
            }

            // ---------------------------------------------------------------------------------
            // Helpers
            // ---------------------------------------------------------------------------------

            /// <summary>A render folder beside the saved model, or in the user's documents.</summary>
            private static string SuggestedRenderFolder(Session session)
            {
                var name = Deliverable.Safe(session.Profile.ProjectName + " viewpoints");

                try
                {
                    var saved = session.SavedPath;

                    if (!string.IsNullOrWhiteSpace(saved))
                    {
                        var folder = Path.GetDirectoryName(saved);
                        if (!string.IsNullOrEmpty(folder)) return Path.Combine(folder!, name);
                    }

                    var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                    return string.IsNullOrEmpty(documents) ? name : Path.Combine(documents, name);
                }
                catch (Exception)
                {
                    return name;
                }
            }

            private static (int Width, int Height) Size(string choice) => choice switch
            {
                "1280 x 720" => (1280, 720),
                "2560 x 1440" => (2560, 1440),
                _ => (1920, 1080),
            };
        }
    }
}
