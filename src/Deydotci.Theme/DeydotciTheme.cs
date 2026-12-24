using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Deydotci.Theme;

/// <summary>
/// The shared Parchment &amp; Oxblood design system for deydotci hosts: warm stone paper grounds,
/// espresso-charcoal ink, oxblood focal accent, self-hosted OFL fonts, and precise motion.
/// </summary>
public static class DeydotciTheme
{
    private const string FontPrefix = "/_theme/fonts/";

    private static readonly Dictionary<string, string> Fonts = new(StringComparer.Ordinal)
    {
        ["newsreader-latin.woff2"] = "Deydotci.Theme.Fonts.newsreader-latin.woff2",
        ["newsreader-latin-italic.woff2"] = "Deydotci.Theme.Fonts.newsreader-latin-italic.woff2",
        ["instrument-sans-latin.woff2"] = "Deydotci.Theme.Fonts.instrument-sans-latin.woff2",
        ["ibm-plex-mono-400.woff2"] = "Deydotci.Theme.Fonts.ibm-plex-mono-400.woff2",
        ["ibm-plex-mono-500.woff2"] = "Deydotci.Theme.Fonts.ibm-plex-mono-500.woff2",
    };

    private static readonly Dictionary<string, byte[]> FontCache = LoadFonts();

    private const string Favicon =
        """<link rel="icon" type="image/svg+xml" href="data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 32 32'%3E%3Crect width='32' height='32' rx='6' fill='%238c2424'/%3E%3Cpath d='M9 8h14v3H9zm0 6.5h14v2.5H9zm0 6h9.5v2.5H9z' fill='%23fcfaf5'/%3E%3C/svg%3E">""";

    public static ThemeData Theme { get; } = Drafting.Theme
        .With(MotionStyles.Precise)
        // Surfaces and ink: Light (Parchment) / Dark (Obsidian Ledger).
        .With(Colors.Canvas, "#f6f3ec", "#141210")
        .With(Colors.Surface, "#fcfaf5", "#1b1815")
        .With(Colors.SurfaceSubtle, "#efeae0", "#24201c")
        .With(Colors.SurfaceRaised, "#fffdf9", "#28231e")
        .With(Colors.Ink, "#1b1917", "#f3eee4")
        .With(Colors.InkMuted, "#5a554e", "#afa79b")
        .With(Colors.InkSubtle, "#736d65", "#8c8478")
        .With(Colors.Border, "#ded8cb", "#312b25")
        .With(Colors.BorderStrong, "#332e29", "#665c52")
        // Actions: ink primary keeps oxblood rare and authoritative.
        .With(Colors.Primary, "#1b1917", "#f3eee4")
        .With(Colors.OnPrimary, "#fcfaf5", "#141210")
        .With(Colors.Accent, "#8c2424", "#e07668")
        .With(Colors.OnAccent, "#fcfaf5", "#141210")
        .With(Colors.AccentSoft, "color-mix(in oklab,var(--ui-accent) 9%,var(--ui-surface))")
        .With(Colors.Focus, "var(--ui-accent)")
        // Status tones.
        .With(Colors.Success, "#22643b", "#65c989")
        .With(Colors.Warning, "#965b10", "#e8b255")
        .With(Colors.Danger, "#b42318", "#f0746b")
        // Typography: self-hosted Newsreader + Instrument Sans + IBM Plex Mono.
        .With(Tokens.Sans, "'Instrument Sans', ui-sans-serif, system-ui, -apple-system, sans-serif")
        .With(Tokens.Heading, "'Newsreader', Georgia, 'Iowan Old Style', serif")
        .With(Tokens.Mono, "'IBM Plex Mono', ui-monospace, 'SFMono-Regular', Menlo, monospace")
        .With(TextRoles.Display, Length.Clamp(Length.Rem(1.875), Length.Rem(1.4) + Length.Vi(2), Length.Rem(2.625)), FontWeight.W500)
        .With(TextRoles.Headline, Length.Clamp(Length.Rem(1.5), Length.Rem(1.2) + Length.Vi(1.2), Length.Rem(2)), FontWeight.W500)
        .With(TextRoles.Title, Length.Rem(1.0625), FontWeight.W600)
        .With(TextRoles.Body, Length.Rem(0.9375), FontWeight.W400)
        .With(TextRoles.Small, Length.Rem(0.8125), FontWeight.W400)
        // Geometry & structure.
        .With(CoreTokens.RadiusSm, 6)
        .With(CoreTokens.RadiusMd, 10)
        .With(CoreTokens.RadiusLg, 16)
        .With(Tokens.ControlHeight, 34)
        .With(Tokens.TouchTarget, 44)
        .With(Tokens.ControlPadding, 12)
        .With(Tokens.CardPadding, 16)
        .With(Tokens.LabelStyle, "plain")
        .With(Tokens.IndicatorStyle, "rule")
        .With(Tokens.PanelStyle, "ruled")
        .With(Tokens.CornerShape, "round");

    /// <summary>Scoped theme for confidential worker details and one-time secret surfaces.</summary>
    public static ThemeData Vault { get; } = new ThemeData()
        .Named("vault")
        .With(Colors.Surface, "#ede8de", "#211d19")
        .With(Colors.SurfaceSubtle, "#e5dfd2", "#2a2520")
        .With(Colors.Border, "#cfc6b5", "#3d352d")
        .With(Colors.BorderStrong, "#8c2424", "#e07668");

    /// <summary>Configures Hyper with the deydotci theme, UI scripts, fonts, and favicon.</summary>
    public static HyperOptions UseDeydotciTheme(this HyperOptions options)
    {
        options.UseHyperUI(Theme);
        options.AddTheme(Vault);
        options.UseToasts();
        options.UseCommandPalette();
        options.UseTree();
        options.AddAssets(typeof(DeydotciTheme), "Styles.theme.css", "Scripts.theme.js");
        options.AddHeadElement(Favicon);
        options.AddHeadElement($"""<link rel="preload" href="{FontPrefix}newsreader-latin.woff2" as="font" type="font/woff2" crossorigin>""");
        options.AddHeadElement($"""<link rel="preload" href="{FontPrefix}instrument-sans-latin.woff2" as="font" type="font/woff2" crossorigin>""");
        return options;
    }

    /// <summary>Maps immutable embedded font endpoints under <c>/_theme/fonts/{file}</c>.</summary>
    public static IEndpointRouteBuilder MapDeydotciThemeAssets(this IEndpointRouteBuilder app)
    {
        app.MapGet(FontPrefix + "{file}", (HttpContext http, string file) =>
        {
            if (!FontCache.TryGetValue(file, out var bytes)) return Results.NotFound();
            http.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            return Results.Bytes(bytes, "font/woff2");
        });
        return app;
    }

    /// <summary>
    /// One button that cycles the colour mode between the system's, light and dark. Hyper keeps the choice in a cookie, and
    /// its CSS shows the icon and the name of the current mode, so the HTML is the same in every mode.
    /// </summary>
    public static Widget ModeButton() =>
        Button(Row(mainAxisSize: MainAxisSize.Min, children: [
            Mode("system", "System", DeydotciIcons.SystemMode),
            Mode("light", "Light", IconName.Sun),
            Mode("dark", "Dark", IconName.Moon),
        ]), Js("hyperTheme.cycle()"), ButtonVariant.Ghost).Class("ui-icon-btn").Attr("title", "Change between the system, light and dark themes");

    private static Widget Mode(string mode, string label, SvgIcon icon) =>
        Row(mainAxisSize: MainAxisSize.Min, children: [Icon(icon), Text("Theme: " + label).Class("dc-visually-hidden")]).Class("hw-mode hw-mode-" + mode);

    private static Dictionary<string, byte[]> LoadFonts()
    {
        var assembly = typeof(DeydotciTheme).Assembly;
        var cache = new Dictionary<string, byte[]>(Fonts.Count, StringComparer.Ordinal);
        foreach (var (file, resource) in Fonts)
        {
            using var stream = assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidOperationException($"Missing embedded font resource '{resource}'.");
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            cache[file] = copy.ToArray();
        }
        return cache;
    }
}

/// <summary>An enabled native <c>&lt;button type="button"&gt;</c> for delegated progressive-enhancement scripts.</summary>
public sealed record PlainButton(Widget Child) : Widget
{
    protected override (bool Width, bool Height) Expands(RenderContext ctx) => (false, false);

    protected override void RenderCore(RenderContext ctx)
    {
        var el = ctx.Element("button", Key, (false, false)).Attr("type", "button");
        el.Open();
        RenderChild(Child, ctx.Child(new LayoutContext { BoundedWidth = false, BoundedHeight = false }));
        el.Close();
    }
}
