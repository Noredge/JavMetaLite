using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using JavMetaLite.App;
using JavMetaLite.Core.Models;
using JavMetaLite.Core.Services;

namespace JavMetaLite.UiSmokeTests;

internal static partial class Program
{
    private static void TestQueueSearchAndReview()
    {
        var language = LocalizationService.CurrentLanguageCode;
        var appearance = WindowVisualTheme.Appearance;
        var root = Directory.CreateTempSubdirectory("JavMetaLite-find-");
        var window = new MainWindow(TestPreferences()) { Width = 1120, Height = 750 };
        T Find<T>(string name) where T : FrameworkElement => (T)window.FindName(name);
        void Click(string name) => ClickWorkspaceButton(window, name);
        void Check(bool condition, string failure)
        {
            if (!condition) throw new InvalidOperationException(failure);
        }
        var shortcut = typeof(MainWindow).GetMethod("ResolveMainShortcut", PrivateInstance)!;
        object? Resolve(Key key, ModifierKeys modifiers = ModifierKeys.None) => shortcut.Invoke(window, [key, modifiers]);
        var query = Find<TextBox>("QueueQuery");
        var list = Find<ListBox>("MovieQueueList");
        var category = Find<ComboBox>("QueueFilterComboBox");
        void FocusSearch()
        {
            typeof(MainWindow).GetMethod("FocusQueueQuery", PrivateInstance)!.Invoke(window, null);
            Check(query.IsKeyboardFocused && query.SelectedText == query.Text, "Search did not open the queue and select the old query.");
        }
        void Search(string text)
        {
            query.Text = text;
            window.UpdateLayout();
        }
        void Settle()
        {
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
        }

        window.Show();
        try
        {
            var header = Find<Grid>("QueueHeader");
            var toggle = Find<Button>("QueueToggleButton");
            var caption = Find<TextBlock>("QueueToggleCaption");
            var glyph = Find<System.Windows.Shapes.Path>("QueueToggleGlyph");
            double IconLeft() => glyph.TranslatePoint(new Point(), window).X;
            void CheckToggle(bool open)
            {
                var hint = LocalizationService.Get(open ? "Desk.CollapseQueue" : "Desk.ExpandQueue");
                Check(toggle.IsVisible && toggle.Focusable && glyph.IsVisible && caption.IsVisible == !open &&
                    Find<Border>("QueuePanel").IsVisible == open && Equals(toggle.ToolTip, hint) &&
                    AutomationProperties.GetName(toggle) == hint, "Queue action or accessible name did not reflect the panel.");
                if (open) return;
                Check(caption.Text == LocalizationService.Get("Desk.QueueShort") && FitsInside(caption, toggle) &&
                    header.Children.OfType<TextBlock>().Single().DesiredSize.Width + 8 <= toggle.TranslatePoint(new Point(), header).X,
                    "The queue button caption was clipped or overlapped the application name.");
            }
            typeof(MainWindow).GetMethod("FocusQueueQuery", PrivateInstance)!.Invoke(window, null);
            Check(Find<Button>("EmptyAddButton").IsVisible && !toggle.IsVisible && !Find<Border>("QueuePanel").IsVisible,
                "Queue search should not open an empty sidebar.");
            Check(Resolve(Key.F2) is null && Resolve(Key.O, ModifierKeys.Control) == Find<Button>("ChooseVideoButton") &&
                Resolve(Key.O, ModifierKeys.Control | ModifierKeys.Shift) is null, "Empty-workspace shortcuts.");
            var paths = new[] { "ARC-101.mp4", "ARC-102.mp4", "BAY-103-CD1.mkv", "BAY-103-CD2.mkv" }
                .Select(name => Path.Combine(root.FullName, name)).ToArray();
            foreach (var path in paths) File.WriteAllBytes(path, [0]);
            File.WriteAllText(Path.ChangeExtension(paths[1], ".nfo"),
                "<movie><id>ARC-102</id><title>海岸来信</title><originaltitle>First Light</originaltitle></movie>");
            WaitForTask((Task)typeof(MainWindow).GetMethod("AddMovieFilesAsync", PrivateInstance)!.Invoke(window, [paths])!);
            Settle();
            var jobs = list.Items.Cast<MovieJob>().ToArray();
            CheckToggle(true);
            var initialIconLeft = IconLeft();
            Check(Math.Abs(header.ActualWidth - Find<Border>("QueuePanel").ActualWidth) < 1,
                "Opening the queue on import misaligned the header.");
            Check(jobs.Length == 3 && jobs.All(j => j.IsSelectedForBatch) && list.SelectedIndex == 0, "Three movies were not imported.");
            var title = Find<TextBox>("TitleEditor");
            Check(title.Text == "" && FindVisualChildren<TextBlock>(title).Any(t => t.IsVisible && t.Text == "ARC-101.mp4"),
                "The missing-title placeholder must show the filename without changing the data.");
            Check(Resolve(Key.F2) == Find<Button>("EditReviewButton"), "F2 edit shortcut.");
            Keyboard.Focus(Find<TextBox>("IdTextBox"));
            QueueTestKey(window, Key.F2);
            Check(window.IsEditingMetadata && Resolve(Key.F2) == Find<Button>("FinishEditButton"), "F2 did not enter edit mode.");
            Check(title.Text == "" && jobs[0].Metadata.Title == "", "A filename placeholder became a saved title.");
            title.Text = "Unpublished draft";
            QueueTestKey(window, Key.F2);
            Check(!window.IsEditingMetadata, "F2 did not finish editing.");
            FocusSearch();
            Search("CD2.mkv");
            Check(list.Items.Count == 1 && list.Items[0] == jobs[2] && jobs[2].VideoPartCount == 2,
                "Searching for a non-primary segment should find the complete movie.");
            foreach (var queryText in new[] { "  Arc102 ", "来信", "first LIGHT", "102.mp4" })
            {
                Search(queryText);
                Check(list.Items.Count == 1 && list.Items[0] == jobs[1] && list.SelectedItem is null &&
                    window.DataContext == jobs[0].Metadata && jobs.All(job => job.IsSelectedForBatch),
                    $"Filtering changed the active review or checked state: {queryText}.");
                Check(Find<TextBlock>("QueueCountText").Text == "1 / 3" &&
                    Find<TextBlock>("HiddenCheckedText").Text == LocalizationService.Get("Desk.HiddenChecked", 2) &&
                    Find<Button>("SelectVisibleButton").IsVisible, "Missing hidden selection count or explicit visible-only action.");
            }
            Check(Find<Button>("RevealReviewButton").IsVisible && !Find<TextBlock>("MoviePosition").IsVisible,
                "A filtered-out active review needs an explicit cue.");
            Click("RevealReviewButton");
            Check(query.Text == "" && list.SelectedItem == jobs[0] && !Find<Button>("RevealReviewButton").IsVisible,
                "Reveal must restore the original review and leave the draft alone.");
            Search("first light");
            QueueTestKey(window, Key.ImeProcessed);
            Check(window.DataContext == jobs[0].Metadata && query.IsKeyboardFocused, "IME composition chose a movie.");
            QueueTestKey(window, Key.Escape);
            Check(query.Text == "" && list.SelectedItem == jobs[0] && jobs[0].Metadata.Title == "Unpublished draft",
                "Escape did not restore the review and its unsaved draft.");
            Search("ARC102");
            QueueTestKey(window, Key.Enter);
            Settle();
            Check(list.SelectedItem == jobs[1] && window.DataContext == jobs[1].Metadata &&
                list.IsKeyboardFocusWithin, "Enter did not focus the first matching movie.");
            Click("SelectVisibleButton");
            Check(jobs.Select(j => j.IsSelectedForBatch).SequenceEqual([false, true, false]) &&
                !Find<TextBlock>("HiddenCheckedText").IsVisible, "Visible-only selection did not replace the previous selection.");
            Search("ARC");
            SetQueueOpen(window, false);
            CheckToggle(false);
            Check(Math.Abs(IconLeft() - initialIconLeft) < 1, "The caption moved the queue icon.");
            Click("PreviousMovieButton");
            Check(window.DataContext == jobs[0].Metadata && Find<TextBlock>("MoviePosition").Text == "1 / 2" &&
                !Find<Button>("PreviousMovieButton").IsEnabled, "Previous movie did not respect a collapsed, filtered queue.");
            Click("NextMovieButton");
            Check(window.DataContext == jobs[1].Metadata && !Find<Button>("NextMovieButton").IsEnabled &&
                !Find<Border>("QueuePanel").IsVisible, "Next movie crossed the filter boundary or reopened the queue.");
            FocusSearch();
            category.SelectedItem = Find<ComboBoxItem>("QueueFilterIssuesItem");
            Settle();
            Check(list.Items.Count == 0 && Find<Button>("ResetQueueFiltersButton").IsVisible &&
                !Find<Button>("SelectVisibleButton").IsVisible && jobs[1].IsSelectedForBatch, "Empty category lost the checked movie.");
            Click("ResetQueueFiltersButton");
            Check(list.Items.Count == 3 && list.SelectedItem == jobs[1] && query.Text == "", "Reset must clear both filters.");
            Search("Unpublished");
            jobs[0].Metadata.Title = "Revised draft";
            Settle();
            Check(list.Items.Count == 0, "An edited title left a stale search match.");
            Click("ClearQueueQuery");
            category.IsDropDownOpen = true;
            Check(Resolve(Key.F2) is null && Resolve(Key.O, ModifierKeys.Control) is null, "An open dropdown leaked shortcuts.");
            category.IsDropDownOpen = false;
            var busy = typeof(MainWindow).GetField("_busy", PrivateInstance)!;
            busy.SetValue(window, true);
            try
            {
                Click("NextMovieButton");
                Check(window.DataContext == jobs[1].Metadata && Resolve(Key.F2) is null &&
                    Resolve(Key.O, ModifierKeys.Control) is null, "Busy state allowed navigation or shortcuts.");
            }
            finally { busy.SetValue(window, false); }

            var drawer = Find<Border>("OutputDrawer");
            var metadata = Find<Border>("MetadataPanel");
            var artwork = Find<Border>("ArtworkPanel");
            var artColumn = (ColumnDefinition)window.FindName("ArtworkColumn");
            artColumn.Width = new GridLength(273);
            Click("QueueToggleButton");
            artColumn.Width = new GridLength(315);
            Click("QueueToggleButton");
            var choice = Find<ComboBox>("LanguageComboBox");
            foreach (var code in UiLanguageCodes.Supported)
            {
                choice.SelectedItem = choice.Items.Cast<ComboBoxItem>().Single(item => Equals(item.Tag, code));
                foreach (var button in new[] { Find<Button>("ChooseVideoButton"), Find<Button>("EmptyAddButton") })
                {
                    var label = LocalizationService.Get("Main.AddMovies");
                    Check(button.ToolTip is string hint && hint == LocalizationService.Get("Desk.AddShortcut") &&
                        hint.Contains("Ctrl+O") && AutomationProperties.GetAcceleratorKey(button) == "Ctrl+O" &&
                        AutomationProperties.GetName(button) == label && button.Content is StackPanel content &&
                        content.Children.OfType<TextBlock>().Select(text => text.Text).SequenceEqual([label]),
                        $"Add movies should show its shortcut only on hover and to assistive tools ({code}).");
                }
                TestTransferTimeEstimate();
                foreach (var theme in new[] { "light", "dark" })
                {
                    WindowVisualTheme.SetAppearance(theme);
                    Click("QueueToggleButton");
                    Settle();
                    CheckToggle(false);
                    Check(artColumn.Width.Value == 315, "Collapsing lost the artwork width for the hidden queue.");
                    Click("QueueToggleButton");
                    Settle();
                    CheckToggle(true);
                    Check(artColumn.Width.Value == 273, "Reopening lost the artwork width for the visible queue.");
                    Click("SaveSettingsToggleButton");
                    foreach (var width in new[] { 930, 1120, 1460, 930 })
                    {
                        SetLayoutTestWidth(window, width);
                        Settle();
                        var desk = Find<Grid>("DeskLayout");
                        Check(drawer.IsVisible && FitsInside(drawer, desk) && FitsInside(metadata, desk) &&
                            metadata.TranslatePoint(new Point(metadata.ActualWidth, 0), desk).X <= drawer.TranslatePoint(new Point(), desk).X &&
                            metadata.ActualWidth >= 300 && artwork.IsVisible == (width >= 1460),
                            $"Settings overlap or missing workspace: {code}/{theme}/{width}.");
                    }
                    Check(Resolve(Key.Escape) == Find<Button>("CloseOutputButton"), "Escape did not target open settings.");
                    Click("CloseOutputButton");
                    Settle();
                    Check(artwork.IsVisible && Math.Abs(artColumn.ActualWidth - 273) < 1 && !drawer.IsVisible,
                        "Closing settings discarded the user's artwork width.");
                }
            }
            var queueColumn = (ColumnDefinition)window.FindName("QueueColumn");
            SetLayoutTestWidth(window, 1460);
            queueColumn.Width = new GridLength(390);
            artColumn.Width = new GridLength(420);
            Settle();
            SetLayoutTestWidth(window, 930);
            Settle();
            Check(metadata.ActualWidth >= 300 && artwork.IsVisible, "Large splitter widths squeezed out the metadata.");
            var batchSearch = Find<Button>("SearchQueueButton");
            var output = Find<Button>("SaveSettingsToggleButton");
            Check(batchSearch.TranslatePoint(new Point(batchSearch.ActualWidth, 0), window).X <=
                output.TranslatePoint(new Point(), window).X - output.Margin.Left + 1,
                "A wide queue clipped the batch search button in a narrow window.");
            SetLayoutTestWidth(window, 1460);
            Settle();
            Check(queueColumn.ActualWidth == 390 && artColumn.ActualWidth == 420, "Enlarging the window lost splitter widths.");
            Check(Math.Abs(header.ActualWidth - queueColumn.ActualWidth) < 1 && IconLeft() > initialIconLeft,
                "The header did not follow the queue splitter.");
            foreach (var size in new[] { 390, 180, 231, 232, 240 })
            {
                queueColumn.Width = new GridLength(size);
                Settle();
                var expandedLeft = IconLeft();
                Check(Math.Abs(header.ActualWidth - queueColumn.ActualWidth) < 1 &&
                    Math.Abs(expandedLeft - initialIconLeft - (size - 240)) < 1,
                    "The open queue toggle did not align with the right edge of the sidebar.");
                Click("QueueToggleButton");
                Settle();
                CheckToggle(false);
                Check(queueColumn.ActualWidth == 0 && Math.Abs(IconLeft() - expandedLeft) < 1, "Collapsing the queue moved its icon.");
                Click("QueueToggleButton");
                Settle();
                CheckToggle(true);
                Check(queueColumn.ActualWidth == size && Math.Abs(IconLeft() - expandedLeft) < 1, "Reopening lost the queue alignment.");
            }
        }
        finally
        {
            window.Close();
            root.Delete(true);
            LocalizationService.ApplyLanguage(language);
            WindowVisualTheme.SetAppearance(appearance);
        }
        Console.WriteLine("UI PASS findByIdTitleAndFile=True selectionScope=True reviewShortcuts=True compactSettings=True transferEta=True");
    }

    private static void TestTransferTimeEstimate()
    {
        static string? Estimate(double done, double total, double seconds) =>
            MainWindow.FormatRemainingTransferTime(done, total, TimeSpan.FromSeconds(seconds));
        static string Label(string unit, params object[] values) =>
            LocalizationService.Get("Desk.Eta", LocalizationService.Get("Desk.Eta" + unit, values));
        if (Estimate(0, 100, 10) != null || Estimate(100, 100, 4) != null ||
            Estimate(10, 100, 1.99) != null || Estimate(99, 100, 20) != null ||
            Estimate(10, 100, 2) != Label("Seconds", 18) ||
            Estimate(10, 100, 10) != Label("Minutes", 2) ||
            Estimate(1, 62, 60) != Label("Hours", 1, 1))
            throw new InvalidOperationException($"Transfer estimate is premature, stale or incorrect in {LocalizationService.CurrentLanguageCode}.");
    }
}
