using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;
using JavMetaLite.App;
using JavMetaLite.Core.Models;

namespace JavMetaLite.UiSmokeTests;

internal static partial class Program
{
    // Opt-in only. Render the app's own visual tree, never a screenshot of the user's desktop.
    private static int RunScreenshots(string[] args)
    {
        if (args.Length != 2 || Directory.Exists(args[1]) || File.Exists(args[1]))
            throw new ArgumentException("Use --screenshots <new output directory>.");
        var output = Directory.CreateDirectory(args[1]).FullName;
        StartIsolatedUi();
        foreach (var locale in new[] { "en", "zh-Hans", "zh-Hant", "ja" })
            RunStabilityTask(CaptureScreenshotsAsync(output, locale));
        return 0;
    }

    private static async Task CaptureScreenshotsAsync(string output, string locale)
    {
        var files = CreateDemoMovies(locale);
        var window = new MainWindow(TestPreferences()) { Width = 1220, Height = 845, ShowInTaskbar = false };
        window.LoadPreferences();
        window.Show();
        try
        {
            var picker = (ComboBox)window.FindName("LanguageComboBox");
            picker.SelectedItem = picker.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, locale));
            WindowVisualTheme.SetAppearance("light");
            await (Task)FinalReviewInvoke(window, "AddMovieFilesAsync", files)!;
            await UntilStableAsync(() => !IsWindowBusy(window) &&
                ((Image)window.FindName("PosterImage")).Source != null &&
                ((Image)window.FindName("FanartImage")).Source != null, "Missing example artwork.");

            var version = ((TextBlock)window.FindName("VersionText")).Text.TrimStart('v');
            if (!Version.TryParse(version, out _)) throw new InvalidOperationException("Expected a release version.");
            string Name(string view) => Path.Combine(output, $"windows-{version}-{view}.{locale}.png");
            await RenderWindowAsync(window, Name("workspace"));

            // Model a second drive without touching it. The preview never executes this plan.
            var preview = new SavePreviewWindow(DemoSavePlan()) { Owner = window, Height = 688 };
            preview.Show();
            try { await RenderWindowAsync(preview, Name("save")); }
            finally { preview.Close(); }
            if (locale is not ("en" or "zh-Hans")) return;

            WindowVisualTheme.SetAppearance("dark");
            if (locale == "en")
            {
                ((TextBox)window.FindName("QueueQuery")).Text = "COAST";
                await RenderWindowAsync(window, Name("workspace-dark"));
            }

            async Task CaptureViewerAsync()
            {
                await UntilStableAsync(() => window.OwnedWindows.OfType<ArtworkViewerWindow>().Any(),
                    "Artwork viewer did not open.");
                var viewer = window.OwnedWindows.OfType<ArtworkViewerWindow>().Single();
                try
                {
                    viewer.Width = 1040;
                    viewer.Height = 810;
                    foreach (var name in new[] { "ArtworkFilmstripToggleButton", "NextButton", "NextButton" })
                        ((Button)viewer.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await UntilStableAsync(() => ((Image)viewer.FindName("ArtworkImage")).Source != null &&
                        !((TextBlock)viewer.FindName("PreloadProgressText")).IsVisible,
                        "Artwork viewer did not load the selected image.");
                    await RenderWindowAsync(viewer, Name("artwork"));
                }
                finally { viewer.Close(); }
            }
            var capture = CaptureViewerAsync();
            ClickWorkspaceButton(window, "ArtworkViewerButton");
            await capture;
        }
        finally { window.Close(); }
    }

    private static SavePlan DemoSavePlan()
    {
        const string source = @"C:\Movies\Tideline.mp4";
        const string folder = @"D:\Library\COAST-101";
        const string target = folder + @"\COAST-101.mp4";
        const string nfo = folder + @"\COAST-101.nfo";
        return new SavePlan(source, target, folder, "COAST-101",
            new JavMetaLite.Core.Models.SaveOptions(true, true, true, false, false, false),
            new OrganizationOptions(OrganizationTargetMode.CustomRootNumberFolder, true, @"D:\Library"),
            [
                new(PlannedChangeKind.CopyAndVerifyVideo, "", target, source),
                new(PlannedChangeKind.OverwriteFile, "", nfo, RequiresOverwrite: true),
                new(PlannedChangeKind.CreateFile, "", folder + @"\COAST-101-poster.jpg"),
                new(PlannedChangeKind.CreateFile, "", folder + @"\COAST-101-fanart.jpg")
            ], [nfo], []) { RequiresVerifiedVideoCopy = true, CrossVolumeVideoBytes = 4608L << 20 };
    }

    private static List<string> CreateDemoMovies(string locale)
    {
        string L(string en, string simplified, string traditional, string ja) => locale switch
        {
            "zh-Hans" => simplified, "zh-Hant" => traditional, "ja" => ja, _ => en
        };
        string[] ids = ["COAST-101", "COAST-102", "COAST-103", "ISLE-201"];
        string[] original = ["Tideline", "First Light", "Harbor", "North Wind"];
        string[] titles =
        [
            L("Tideline", "潮汐来信", "潮汐來信", "潮の便り"),
            L("First Light", "初光", "初光", "夜明けの光"),
            L("Harbor", "静湾", "靜灣", "入り江"),
            L("North Wind", "北风", "北風", "北風")
        ];
        var paths = new List<string>();
        for (var i = 0; i < ids.Length; i++)
        {
            var folder = Directory.CreateDirectory(Path.Combine(TestSettingsRoot.Value.FullName, locale, ids[i]));
            var path = Path.Combine(folder.FullName, ids[i]);
            File.WriteAllBytes(path + ".mp4", [0]);
            paths.Add(path + ".mp4");
            new XElement("movie",
                new XElement("title", titles[i]), new XElement("originaltitle", original[i]),
                new XElement("id", ids[i]), new XElement("premiered", "2025-09-18"), new XElement("runtime", "92"),
                new XElement("studio", L("North Pier Films", "北岸影像", "北岸影像", "北岸フィルム")),
                new XElement("director", L("Marin Vale", "江澄", "江澄", "江 澄")),
                new XElement("tag", "Label: North Pier"),
                new XElement("actor", new XElement("name", L("Lin Yue", "林越", "林越", "林 越"))),
                new XElement("rating", "8.2"),
                new XElement("genre", L("Documentary", "纪录片", "紀錄片", "ドキュメンタリー")),
                new XElement("genre", L("Coast", "海岸", "海岸", "海岸")),
                new XElement("plot", L(
                    "A lighthouse keeper records the coastal station’s final season. Tide tables and handwritten letters tell the story of a small town and the boats that call it home.",
                    "海岸观测站即将关闭。灯塔看守人翻出多年的潮汐表和手写信，沿着一艘艘渔船的归航记录，讲述港口小镇的往事。",
                    "海岸觀測站即將關閉。燈塔看守人翻出多年的潮汐表和手寫信，沿著一艘艘漁船的歸航紀錄，講述港口小鎮的往事。",
                    "閉鎖を間近に控えた海岸観測所。灯台守が長年書きためた潮汐表や手紙をひもとき、漁船の帰港記録から小さな港町の歩みをたどる。"))
            ).Save(path + ".nfo");
            DrawDemoArtwork(path + "-poster.png", i, 500, 720, original[i]);
            DrawDemoArtwork(path + "-fanart.png", i, 1080, 680, original[i]);
            if (i != 0) continue;
            var stills = folder.CreateSubdirectory("extrafanart");
            for (var j = 0; j < 3; j++)
                DrawDemoArtwork(Path.Combine(stills.FullName, $"fanart{j + 1}.png"), j, 960, 540, null);
        }
        return paths;
    }

    private static async Task RenderWindowAsync(Window window, string path)
    {
        await Task.Delay(350); // Let the normal cross-fade and theme transitions finish.
        await window.Dispatcher.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
        var content = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        var bounds = new Rect(content.RenderSize);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(window.Background, null, bounds);
            dc.DrawRectangle(new VisualBrush(content) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = bounds },
                null, bounds);
        }
        WriteDemoPng(visual, (int)Math.Ceiling(bounds.Width), (int)Math.Ceiling(bounds.Height), path);
        Console.WriteLine(Path.GetFileName(path));
    }

    private static void WriteDemoPng(Visual visual, int width, int height, string path)
    {
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        encoder.Save(file);
    }

    private static void DrawDemoArtwork(string path, int variant, int width, int height, string? title)
    {
        string[][] colors =
        [
            ["#F2DDB2", "#F19259", "#8FB6AD", "#477B7C", "#25555C", "#153B48"],
            ["#FFE3BB", "#EBA453", "#CEAB8D", "#AA7968", "#8D5344", "#553B40"],
            ["#D7E2C9", "#F0BC76", "#95B99F", "#618977", "#335E57", "#1B4246"],
            ["#E2E0DB", "#F3BB84", "#9BB5CE", "#658BA5", "#455D79", "#223650"]
        ];
        var palette = colors[variant].Select(hex => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex))).ToArray();
        var paper = new SolidColorBrush(Color.FromRgb(255, 241, 215));
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            Point P(double x, double y) => new(width * x, height * y);
            void Shape(Brush brush, string data) => dc.DrawGeometry(brush, null, Geometry.Parse(data));
            dc.DrawRectangle(new LinearGradientBrush(palette[0].Color, paper.Color, 90), null, new Rect(0, 0, width, height));
            dc.DrawEllipse(palette[1], null, P(.69 - variant * .06, .30), height * .13, height * .13);
            // The coast uses normalized coordinates. Scale buildings uniformly to keep their proportions.
            dc.PushTransform(new ScaleTransform(width / 1000d, height / 1000d));
            Shape(palette[2], "M0,440 L130,407 245,466 420,392 562,456 701,430 880,483 1000,438 1000,535 0,535Z");
            Shape(palette[3], "M0,510 H1000 V1000 H0Z");
            for (var j = 0; j < 58; j++)
            {
                var x = j * 137 % 1000;
                var y = 523 + j % 14 * 16;
                dc.DrawLine(new Pen(j % 3 == 0 ? paper : palette[2], 1.5), new Point(x, y), new Point(x + 30 + j % 5 * 18, y));
            }
            Shape(palette[4], "M0,485 L91,461 232,492 312,539 419,573 484,610 312,634 108,608 0,648Z");
            Shape(palette[5], "M0,692 L135,742 246,713 437,782 631,717 740,671 891,642 1000,573 1000,1000 0,1000Z");
            dc.Pop();
            dc.PushTransform(new TranslateTransform(width * .21, height * .497));
            dc.PushTransform(new ScaleTransform(height / 1000d, height / 1000d));
            Shape(paper, "M-20,0 L-10,-156 10,-156 20,0Z");
            Shape(palette[4], "M-16,-63 L-13,-103 13,-103 16,-63Z");
            Shape(palette[5], "M-20,-152 H20 V-160 H14 V-181 H19 L0,-201 -19,-181 H-14 V-160 H-20Z");
            Shape(paper, "M-8,-165 H8 V-177 H-8Z");
            dc.Pop();
            dc.Pop();
            if (title != null)
            {
                void Text(string value, double top, double size, Brush ink) =>
                    dc.DrawText(new FormattedText(value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        new Typeface("Bahnschrift"), size, ink, 1), P(.065, top));
                Text("N O R T H   P I E R   F I L M S", .062, height * .022, palette[5]);
                Text(title.ToUpperInvariant(), .77, Math.Min(width * (title.Length > 8 ? .14 : .165), height * .143), paper);
                Text("C O A S T A L   F I E L D   N O T E S", .913, height * .020, palette[0]);
            }
        }
        WriteDemoPng(visual, width, height, path);
    }
}
