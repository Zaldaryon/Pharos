using System.Reflection;
using Xunit;
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.UI;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.UI;

public sealed class WindowSettingsSpace : IClientSettingsSpace
{
    public IReadOnlyList<ClientSettingsFactor> Factors { get; } = [new("guiScale", 1f, 2f)];
}

public class WindowLayoutTests
{
    [Theory]
    [InlineData("1280x720", 1280, 720, 1f)]
    [InlineData("1920X1080@1.5", 1920, 1080, 1.5f)]
    public void Parse_ReadsSizeAndScale(string text, int width, int height, float scale) =>
        Assert.Equal(new WindowLayout(width, height, scale), WindowLayout.Parse(text));

    [Theory]
    [InlineData("1280")]
    [InlineData("axb")]
    [InlineData("1280x720@")]
    public void Parse_RefusesWhatIsNotASize(string text) => Assert.Throws<FormatException>(() => WindowLayout.Parse(text));

    [Fact]
    public void Parse_RefusesWindowsBelowTheGamesMinimum() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => WindowLayout.Parse("500x300"));

    [Fact]
    public void WindowSizes_GivesEverySizeAtEveryScale()
    {
        WindowSizesAttribute sizes = new("800x600", "1280x720", "2560x1080", "3840x2160") { GuiScales = [0.5f, 1.5f, 4f] };
        string[] rows = [.. sizes.GetData(typeof(WindowLayoutTests).GetMethod(nameof(WindowSizes_GivesEverySizeAtEveryScale))!).Select(r => r[0].ToString()!)];

        Assert.Equal(
            [
                "800x600@0.5", "800x600@1.5", "800x600@4",
                "1280x720@0.5", "1280x720@1.5", "1280x720@4",
                "2560x1080@0.5", "2560x1080@1.5", "2560x1080@4",
                "3840x2160@0.5", "3840x2160@1.5", "3840x2160@4",
            ],
            rows);
    }

    [Fact]
    public void WindowSizes_KeepsEachSizesOwnScale_WhenNoScalesAreGiven()
    {
        WindowSizesAttribute sizes = new("1280x720@1.5", "800x600");
        string[] rows = [.. sizes.GetData(typeof(WindowLayoutTests).GetMethod(nameof(WindowSizes_KeepsEachSizesOwnScale_WhenNoScalesAreGiven))!).Select(r => r[0].ToString()!)];

        Assert.Equal(["1280x720@1.5", "800x600@1"], rows);
    }

    [WindowSizes("1280x720")]
    [ClientSettingsMatrix("guiScale:1.5")]
    private static void Combined()
    {
    }

#pragma warning disable xUnit1008 // This method exists only to test an invalid data-attribute combination.
    [WindowSizes("1280x720")]
    [ClientSettingsPairwise(typeof(WindowSettingsSpace))]
    private static void CombinedPairwise()
    {
    }
#pragma warning restore xUnit1008

    [Fact]
    public void WindowSizes_RefusesToBeCombinedWithASettingsMatrix()
    {
        MethodInfo combined = typeof(WindowLayoutTests).GetMethod(nameof(Combined), BindingFlags.NonPublic | BindingFlags.Static)!;
        Assert.Throws<ArgumentException>(() => new WindowSizesAttribute("1280x720").GetData(combined).ToList());
    }

    [Fact]
    public void WindowSizes_RefusesToBeCombinedWithAPairwiseSettingsMatrix()
    {
        MethodInfo combined = typeof(WindowLayoutTests).GetMethod(nameof(CombinedPairwise), BindingFlags.NonPublic | BindingFlags.Static)!;
        ArgumentException error = Assert.Throws<ArgumentException>(() => new WindowSizesAttribute("1280x720").GetData(combined).ToList());
        Assert.Contains("[ClientSettingsPairwise]", error.Message);
    }

    [Fact]
    public void SettingsMatrix_TakesKeyValueSettingsBesidePresets()
    {
        ClientSettingsProfile profile = ClientSettingsMatrixAttribute.Profile("guiScale:1.5");
        Assert.Equal("1.5", profile.Values["guiScale"]);
        Assert.Equal("guiScale:1.5", profile.Name);
        Assert.Equal("high", ClientSettingsMatrixAttribute.Profile("high").Name);
    }

    private static GuiElementInfo Button(string key, double x, double y, double w = 100, double h = 30, string composer = "main") =>
        new("D", composer, key, "GuiElementTextButton", x, y, w, h, key, true);

    [Fact]
    public void DialogOnScreen_NamesWhatIsOff_AndSkipsClippedContent()
    {
        DialogLayout fits = new("D", 800, 600, 1, [new ComposerBounds("main", 100, 100, 300, 200)], [Button("a", 120, 120), Button("scrolled", 120, 900) with { IsClipped = true }]);
        PharosAssert.DialogOnScreen(fits);

        DialogLayout spills = fits with { Elements = [Button("a", 120, 120), Button("below", 120, 900)] };
        Assert.Contains("'below'", Assert.Throws<PharosAssertException>(() => PharosAssert.DialogOnScreen(spills)).Message);

        DialogLayout wide = new("D", 800, 600, 1, [new ComposerBounds("main", -100, 100, 1000, 200)], [Button("a", 750, 120)]);
        PharosAssertException error = Assert.Throws<PharosAssertException>(() => PharosAssert.DialogOnScreen(wide));
        Assert.Contains("100 px past the left edge", error.Message);
        Assert.Contains("'a'", error.Message);
    }

    [Fact]
    public void NoOverlappingElements_ComparesButtonsAndText_NotContainers()
    {
        GuiElementInfo background = new("D", "main", "bg", "GuiElementDialogBackground", 0, 0, 500, 500, null, false);
        DialogLayout clean = new("D", 800, 600, 1, [], [background, Button("a", 10, 10), Button("b", 10, 50), Button("c", 10, 10, composer: "other")]);
        PharosAssert.NoOverlappingElements(clean);

        DialogLayout overlap = new("D", 800, 600, 1, [], [Button("a", 10, 10), Button("b", 60, 30)]);
        PharosAssertException error = Assert.Throws<PharosAssertException>(() => PharosAssert.NoOverlappingElements(overlap));
        Assert.Contains("'a' (GuiElementTextButton) and 'b'", error.Message);
        Assert.Contains("50x10 px", error.Message);
    }

    [Fact]
    public void UsesColorPreset_RequiresEverySelectedTextStyleToChange()
    {
        DialogTextStyleSnapshot before = TextStyles(1, 1f, 1f, ("semantic", [0.2, 0.4, 0.6, 1]), ("constant", [1, 1, 1, 1]));
        DialogTextStyleSnapshot after = TextStyles(2, 1f, 1f, ("semantic", [0.8, 0.3, 0.1, 1]), ("constant", [1, 1, 1, 1]));

        PharosAssert.UsesColorPreset(before, after, "main/semantic/text");
        PharosAssertException error = Assert.Throws<PharosAssertException>(() => PharosAssert.UsesColorPreset(before, after, "main/constant/text"));
        Assert.Contains("main/constant/text", error.Message);
        Assert.Contains("kept color", error.Message);
    }

    [Fact]
    public void UsesColorPreset_CanSelectButtonNormalFontWithoutCheckingItsHoverFont()
    {
        DialogTextStyleSnapshot before = new("Dialog", 1, 1f, 1f,
        [
            new DialogTextStyle("main", "button", "normal", 12, [0.2, 0.4, 0.6, 1]),
            new DialogTextStyle("main", "button", "pressed", 12, [1, 1, 1, 1]),
        ]);
        DialogTextStyleSnapshot after = new("Dialog", 2, 1f, 1f,
        [
            new DialogTextStyle("main", "button", "normal", 12, [0.8, 0.3, 0.1, 1]),
            new DialogTextStyle("main", "button", "pressed", 12, [1, 1, 1, 1]),
        ]);

        PharosAssert.UsesColorPreset(before, after, "main/button/normal");
        Assert.Throws<PharosAssertException>(() => PharosAssert.UsesColorPreset(before, after, "main/button/pressed"));
    }

    [Fact]
    public void DialogTextStyleSnapshots_ValidateAndCopyTheirCollections()
    {
        Assert.Throws<ArgumentNullException>(() => new DialogTextStyleSnapshot("Dialog", 1, 1f, 1f, null!));
        Assert.Throws<ArgumentException>(() => new DialogTextStyleSnapshot(" ", 1, 1f, 1f, []));
        Assert.Throws<ArgumentException>(() => new DialogTextStyleSnapshot("Dialog", 1, 1f, 1f, new DialogTextStyle[] { null! }));
        Assert.Throws<ArgumentNullException>(() => new DialogTextStyle("main", "label", "text", 12, null!));
        Assert.Throws<ArgumentException>(() => new DialogTextStyle("main", " ", "text", 12, [1, 1, 1, 1]));
        Assert.Throws<ArgumentException>(() => new DialogTextStyle("main", "label", "text", 12, [1, 1, 1]));
        Assert.Throws<ArgumentException>(() => new DialogTextStyle("main", "label", "text", 12, [double.NaN, 1, 1, 1]));

        double[] color = [0.2, 0.4, 0.6, 1];
        DialogTextStyle style = new("main", "label", "text", 12, color);
        List<DialogTextStyle> styles = [style];
        DialogTextStyleSnapshot snapshot = new("Dialog", 1, 1f, 1f, styles);

        color[0] = 0.9;
        styles.Clear();

        Assert.Equal(0.2, style.Color[0]);
        Assert.Single(snapshot.Styles);
    }

    [Fact]
    public void TextScalesWithFontSize_UsesActualUnscaledFontAndRequiresFixedGuiScale()
    {
        DialogTextStyleSnapshot small = TextStyles(1, 0.75f, 1f, ("label", [1, 1, 1, 1], 9));
        DialogTextStyleSnapshot large = TextStyles(1, 1.25f, 1f, ("label", [1, 1, 1, 1], 15));

        PharosAssert.TextScalesWithFontSize(small, large, "main/label/text");
        DialogTextStyleSnapshot wrongSize = TextStyles(1, 1.25f, 1f, ("label", [1, 1, 1, 1], 12));
        PharosAssertException error = Assert.Throws<PharosAssertException>(() => PharosAssert.TextScalesWithFontSize(small, wrongSize, "main/label/text"));
        Assert.Contains("expected 1.667", error.Message);

        DialogTextStyleSnapshot differentGuiScale = TextStyles(1, 1.25f, 2f, ("label", [1, 1, 1, 1], 15));
        Assert.Throws<ArgumentException>(() => PharosAssert.TextScalesWithFontSize(small, differentGuiScale, "main/label/text"));
    }

    private static DialogTextStyleSnapshot TextStyles(
        int preset,
        float fontSizeSetting,
        float guiScale,
        params (string Key, double[] Color, double FontSize)[] styles) =>
        new("Dialog", preset, fontSizeSetting, guiScale,
            styles.Select(style => new DialogTextStyle("main", style.Key, "text", style.FontSize, style.Color)).ToArray());

    private static DialogTextStyleSnapshot TextStyles(
        int preset,
        float fontSizeSetting,
        float guiScale,
        params (string Key, double[] Color)[] styles) =>
        new("Dialog", preset, fontSizeSetting, guiScale,
            styles.Select(style => new DialogTextStyle("main", style.Key, "text", 12, style.Color)).ToArray());
}

/// <summary>Window sizes, GUI scales and dialog layout on an engine-mode client booted at 640x360.</summary>
[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
[ServerMods("TestMods/pharoslayoutmod")]
public class LiveWindowLayoutTests : ClientServerScenarioBase
{
    protected override HeadlessClientOptions ClientOptions => new()
    {
        BootMode = ClientBootMode.Engine,
        Width = 640,
        Height = 360,
    };

    [ClientServerScenario]
    public async Task Resize_ChangesWhatTheGameRenders_EvenPastTheScreen()
    {
        Assert.Equal((640, 360), (Client!.Window.CurrentWidth, Client.Window.CurrentHeight));

        await Client.Window.ResizeAsync(1920, 1080);
        FramebufferSnapshot big = Client.CaptureFrame();
        Assert.Equal((1920, 1080), (big.Width, big.Height));
        Assert.True(big.RawRgba.Distinct().Count() > 4, "The resized frame is blank");

        await Client.Window.ResizeAsync(800, 600);
        Assert.Equal((800, 600), (Client.Window.CurrentWidth, Client.Window.CurrentHeight));
        Assert.Equal(800, Client.CaptureFrame().Width);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Client.Window.ResizeAsync(500, 300));
    }

    [ClientServerScenario]
    public async Task ASizeLeftChanged_IsPutBack_ForTheNextTest_Part1()
    {
        Assert.Equal((640, 360), (Client!.Window.CurrentWidth, Client.Window.CurrentHeight));
        await Client.Window.ResizeAsync(1024, 768);
    }

    [ClientServerScenario]
    public async Task ASizeLeftChanged_IsPutBack_ForTheNextTest_Part2()
    {
        Assert.Equal((640, 360), (Client!.Window.CurrentWidth, Client.Window.CurrentHeight));
        Assert.Equal(640, Client.CaptureFrame().Width);
        await Client.Window.ResizeAsync(1024, 768);
    }

    [ClientTheory]
    [WindowSizes("1280x720", "800x600", GuiScales = [1f, 1.5f])]
    public async Task ADialogThatFits_FitsAtEverySizeAndScale(WindowLayout layout)
    {
        await using IAsyncDisposable _ = await Client!.Window.UseAsync(layout);
        DialogLayout dialog = await OpenAsync("ok");

        Assert.Equal((layout.Width, layout.Height), (dialog.ScreenWidth, dialog.ScreenHeight));
        Assert.Equal(layout.GuiScale, dialog.GuiScale);
        PharosAssert.DialogOnScreen(dialog);
        PharosAssert.NoOverlappingElements(dialog);
    }

    [ClientServerScenario]
    public async Task ADialogFitsAtSupportedWindowSizesAndGuiScaleExtremes()
    {
        (int Width, int Height)[] sizes = [(800, 600), (1280, 720)];
        float[] scales = [0.5f, 4f];

        foreach ((int width, int height) in sizes)
        {
            foreach (float scale in scales)
            {
                await using IAsyncDisposable _ = await Client!.Window.UseAsync(new WindowLayout(width, height, scale));
                DialogLayout dialog = await OpenAsync("ok");

                Assert.Equal((width, height), (dialog.ScreenWidth, dialog.ScreenHeight));
                Assert.Equal(scale, dialog.GuiScale);
                if (scale == 4f)
                {
                    Assert.Contains("does not fit on screen", Assert.Throws<PharosAssertException>(() => PharosAssert.DialogOnScreen(dialog)).Message);
                }
                else
                {
                    PharosAssert.DialogOnScreen(dialog);
                    PharosAssert.NoOverlappingElements(dialog);
                }

            }
        }
    }

    [ClientServerScenario]
    public async Task WindowLayoutRestoreCanRetryAfterAnInnerSettingsHandleIsDisposed()
    {
        IAsyncDisposable layout = await Client!.Window.UseAsync(new WindowLayout(800, 600, 2f));
        IDisposable inner = Client.Settings.Apply(ClientSettingsProfile.Of("inner setting", ("pharos:inner-window-setting", true)));

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await layout.DisposeAsync());
        inner.Dispose();
        await layout.DisposeAsync();

        Assert.Equal((640, 360), (Client.Window.CurrentWidth, Client.Window.CurrentHeight));
        Assert.Null(Client.Settings.Get("pharos:inner-window-setting"));
    }

    [ClientServerScenario]
    public async Task AWideDialog_FitsAt1280_AndIsOffScreenAt800()
    {
        await Client!.Window.ResizeAsync(1280, 720);
        PharosAssert.DialogOnScreen(await OpenAsync("wide"));

        await Client.Window.ResizeAsync(800, 600);
        PharosAssertException error = Assert.Throws<PharosAssertException>(() => PharosAssert.DialogOnScreen(Client.Ui!.Layout("PharosLayoutDialog")));
        Assert.Contains("past the left edge", error.Message);
        Assert.Contains("past the right edge", error.Message);
    }

    [ClientServerScenario]
    public async Task OverlappingButtons_AreNamed()
    {
        await Client!.Window.ResizeAsync(1280, 720);
        await OpenAsync("overlap");

        PharosAssertException error = Assert.Throws<PharosAssertException>(() => PharosAssert.NoOverlappingElements(Client, "PharosLayoutDialog"));
        Assert.Contains("'first'", error.Message);
        Assert.Contains("'second'", error.Message);
        PharosAssert.DialogOnScreen(Client, "PharosLayoutDialog");
    }

    [ClientServerScenario]
    public async Task TheEscapeMenu_FitsWithoutOverlaps()
    {
        await Client!.Window.ResizeAsync(800, 600);
        Client.Input.PressKey(Vintagestory.API.Client.GlKeys.Escape);
        Assert.True(await StepUntilAsync(() => Client.Ui!.IsOpen("GuiDialogEscapeMenu"), maxFrames: 60), "Escape did not open the menu");
        await Session!.StepFramesAsync(2);

        DialogLayout menu = Client.Ui!.Layout("GuiDialogEscapeMenu");
        Assert.Contains(menu.Elements, e => e.Type == "GuiElementTextButton");
        PharosAssert.DialogOnScreen(menu);
        PharosAssert.NoOverlappingElements(menu);
    }

    [ClientTheory]
    [Languages("en", "de", "ar", "ja", "th", "pseudo-long")]
    public async Task ShortLocalizedLabel_FitsAcrossLanguages(string lang)
    {
        using IDisposable _ = Client!.Lang.Use(lang);
        await OpenAsync("lang-ok");

        PharosAssert.NoTextOverflow(Client, "PharosLayoutDialog");
    }

    [ClientServerScenario]
    public async Task OverflowingGermanText_IsNamedWithElementLanguageAndPixels()
    {
        using (Client!.Lang.Use("en"))
        {
            await OpenAsync("overflow");
            PharosAssert.NoTextOverflow(Client, "PharosLayoutDialog");
        }

        using (Client.Lang.Use("de"))
        {
            await OpenAsync("overflow");
            PharosAssertException error = Assert.Throws<PharosAssertException>(() => PharosAssert.NoTextOverflow(Client, "PharosLayoutDialog"));
            Assert.Contains("'tight-label'", error.Message);
            Assert.Contains("(de)", error.Message);
            Assert.Contains("px", error.Message);
        }

        Zaldaryon.Pharos.Translations.LanguageLayoutReport report = Client.Lang.LayoutReport("PharosLayoutDialog");
        Assert.True(report.HasOverflows);
        Assert.Contains("tight-label", report.ToMarkdown());
    }

    [ClientServerScenario]
    public async Task RightToLeftRendered_ChecksAlignmentInArabic()
    {
        using IDisposable _ = Client!.Lang.Use("ar");

        await OpenAsync("rtl");
        PharosAssert.RightToLeftRendered(Client, "PharosLayoutDialog");

        await OpenAsync("rtl-mixed");
        PharosAssertException error = Assert.Throws<PharosAssertException>(() => PharosAssert.RightToLeftRendered(Client, "PharosLayoutDialog"));
        Assert.Contains("'left-label'", error.Message);

        await OpenAsync("lang-ok");
        PharosAssert.RightToLeftRendered(Client, "PharosLayoutDialog");
        Assert.NotEmpty(Client.Lang.LayoutReport("PharosLayoutDialog").Warnings);
    }

    [ClientServerScenario]
    public async Task TextStyleAssertions_ComparePresetColorsAndFontSizeIndependentlyOfGuiScale()
    {
        DialogTextStyleSnapshot presetOne;
        DialogTextStyleSnapshot presetTwo;
        await using (await Client!.Settings.UseColorPresetAsync(1))
        {
            await OpenAsync("accessibility");
            presetOne = Client.Ui!.TextStyles("PharosLayoutDialog");

            await using (await Client.Settings.UseColorPresetAsync(2))
            {
                presetTwo = Client.Ui.TextStyles("PharosLayoutDialog");
            }

            Client.Ui.Close("PharosLayoutDialog");
        }

        DialogTextStyleSnapshot small;
        using (Client!.Settings.Apply(ClientSettingsProfile.Of("small text", ("fontSize", 0.75f))))
        {
            await OpenAsync("accessibility");
            small = Client.Ui!.TextStyles("PharosLayoutDialog");
            Client.Ui.Close("PharosLayoutDialog");
        }

        DialogTextStyleSnapshot large;
        using (Client.Settings.Apply(ClientSettingsProfile.Of("large text", ("fontSize", 1.25f))))
        {
            await OpenAsync("accessibility");
            large = Client.Ui!.TextStyles("PharosLayoutDialog");
        }

        Assert.Equal(small.GuiScale, large.GuiScale);
        string presetLabel = presetOne.Styles.Single(style => style.ElementKey == "preset-label").StyleId;
        string constantLabel = presetOne.Styles.Single(style => style.ElementKey == "constant-label").StyleId;
        string fontLabel = small.Styles.Single(style => style.ElementKey == "font-label").StyleId;

        Assert.Contains(presetOne.Styles, style => style.ElementKey == "button" && style.Part == "normal");
        Assert.Contains(presetOne.Styles, style => style.ElementKey == "button" && style.Part == "pressed");
        PharosAssert.UsesColorPreset(presetOne, presetTwo, presetLabel);
        PharosAssert.TextScalesWithFontSize(small, large, fontLabel);
        PharosAssertException hardCodedColor = Assert.Throws<PharosAssertException>(() => PharosAssert.UsesColorPreset(presetOne, presetTwo, constantLabel));
        Assert.Contains("constant-label", hardCodedColor.Message);
    }

    private async Task<DialogLayout> OpenAsync(string mode)
    {
        await Client!.Commands.ExecuteSuccessAsync(".pharoslayout open " + mode);
        await Session!.StepFramesAsync(2);
        return Client.Ui!.Layout("PharosLayoutDialog");
    }
}
