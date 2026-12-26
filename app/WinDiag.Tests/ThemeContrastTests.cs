using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace WinDiag.Tests;

/// <summary>Verifica razões de contraste WCAG 2.1 das paletas clara e escura definidas em ThemeManager.</summary>
public class ThemeContrastTests
{
    private static readonly string[] SurfaceKeys = { "BgBrush", "PanelBrush", "SideBrush", "PanelAltBrush" };
    private static readonly string[] SemanticKeys = { "OkBrush", "InfoBrush", "WarnBrush", "BadBrush" };

    /// <summary>Localiza a raiz do repositório a partir do diretório de execução dos testes.</summary>
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "app", "WinDiag.sln"))) return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("Repository root (app\\WinDiag.sln) not found from " + AppContext.BaseDirectory);
    }

    /// <summary>Extrai os literais string de um campo array estático em ThemeManager.cs.</summary>
    private static string[] ReadStringArray(TypeDeclarationSyntax type, string fieldName)
    {
        var field = type.Members.OfType<FieldDeclarationSyntax>()
            .FirstOrDefault(f => f.Declaration.Variables.Any(v => v.Identifier.Text == fieldName))
            ?? throw new InvalidOperationException($"Field '{fieldName}' not found in ThemeManager.cs.");
        var variable = field.Declaration.Variables.First(v => v.Identifier.Text == fieldName);
        var expr = variable.Initializer?.Value ?? throw new InvalidOperationException($"Field '{fieldName}' has no initializer.");

        var items = expr switch
        {
            ArrayCreationExpressionSyntax a when a.Initializer != null => a.Initializer.Expressions,
            ImplicitArrayCreationExpressionSyntax a => a.Initializer.Expressions,
            InitializerExpressionSyntax i => i.Expressions,
            _ => throw new InvalidOperationException($"Unsupported initializer for '{fieldName}': {expr.Kind()}")
        };

        return items.Select(e => e is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression)
            ? lit.Token.ValueText
            : throw new InvalidOperationException($"Non-literal entry in '{fieldName}': {e}")).ToArray();
    }

    /// <summary>Carrega o mapa chave->hex da paleta diretamente do código-fonte de ThemeManager.cs.</summary>
    private static Dictionary<string, string> LoadPalette(bool dark)
    {
        var path = Path.Combine(FindRepoRoot(), "app", "WinDiag.App", "Themes", "ThemeManager.cs");
        var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(path), new CSharpParseOptions(LanguageVersion.Latest), path);
        var type = tree.GetCompilationUnitRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()
            .First(c => c.Identifier.Text == "ThemeManager");

        var keys = ReadStringArray(type, "Keys");
        var colors = ReadStringArray(type, dark ? "DarkColors" : "LightColors");
        Assert.Equal(keys.Length, colors.Length);

        var map = new Dictionary<string, string>(keys.Length, StringComparer.Ordinal);
        for (int i = 0; i < keys.Length; i++) map[keys[i]] = colors[i];
        return map;
    }

    /// <summary>Converte um canal sRGB [0,1] para luminância linear segundo WCAG 2.1.</summary>
    private static double ToLinear(double channel) =>
        channel <= 0.03928 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);

    /// <summary>Calcula a luminância relativa WCAG 2.1 de uma cor "#RRGGBB".</summary>
    private static double RelativeLuminance(string hex)
    {
        var h = hex.TrimStart('#');
        if (h.Length != 6) throw new ArgumentException($"Expected #RRGGBB color, got '{hex}'.", nameof(hex));
        double r = Convert.ToInt32(h[..2], 16) / 255.0;
        double g = Convert.ToInt32(h.Substring(2, 2), 16) / 255.0;
        double b = Convert.ToInt32(h.Substring(4, 2), 16) / 255.0;
        return 0.2126 * ToLinear(r) + 0.7152 * ToLinear(g) + 0.0722 * ToLinear(b);
    }

    /// <summary>Calcula a razão de contraste WCAG 2.1 entre duas cores opacas.</summary>
    private static double ContrastRatio(string hexA, string hexB)
    {
        double la = RelativeLuminance(hexA);
        double lb = RelativeLuminance(hexB);
        double lighter = Math.Max(la, lb);
        double darker = Math.Min(la, lb);
        return (lighter + 0.05) / (darker + 0.05);
    }

    /// <summary>Garante que o texto principal, secundário, semântico, selos e botões de destaque atendem ao contraste WCAG 2.1.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PaletteMeetsWcagContrastRequirements(bool dark)
    {
        var theme = dark ? "Dark" : "Light";
        var p = LoadPalette(dark);

        foreach (var surface in SurfaceKeys)
        {
            double textRatio = ContrastRatio(p["TextBrush"], p[surface]);
            Assert.True(textRatio >= 7.0, $"{theme} TextBrush ({p["TextBrush"]}) vs {surface} ({p[surface]}) = {textRatio:F2}:1 < 7.0:1");

            double mutedRatio = ContrastRatio(p["MutedBrush"], p[surface]);
            Assert.True(mutedRatio >= 4.5, $"{theme} MutedBrush ({p["MutedBrush"]}) vs {surface} ({p[surface]}) = {mutedRatio:F2}:1 < 4.5:1");
        }

        foreach (var key in SemanticKeys.Append("AccentBrush"))
        {
            double ratio = ContrastRatio(p[key], p["PanelBrush"]);
            Assert.True(ratio >= 4.5, $"{theme} {key} ({p[key]}) vs PanelBrush ({p["PanelBrush"]}) = {ratio:F2}:1 < 4.5:1");
        }

        foreach (var key in SemanticKeys)
        {
            double ratio = ContrastRatio(p["BadgeTextBrush"], p[key]);
            Assert.True(ratio >= 4.5, $"{theme} BadgeTextBrush ({p["BadgeTextBrush"]}) vs {key} ({p[key]}) = {ratio:F2}:1 < 4.5:1");
        }

        double onAccentRatio = ContrastRatio(p["OnAccentBrush"], p["AccentBrush"]);
        Assert.True(onAccentRatio >= 4.5, $"{theme} OnAccentBrush ({p["OnAccentBrush"]}) vs AccentBrush ({p["AccentBrush"]}) = {onAccentRatio:F2}:1 < 4.5:1");
    }

    /// <summary>Garante que ThemeManager expõe GetPaletteHex(bool) e mantém exatamente 29 chaves nas duas paletas.</summary>
    [Fact]
    public void ThemeManagerExposesGetPaletteHexWith29Entries()
    {
        var path = Path.Combine(FindRepoRoot(), "app", "WinDiag.App", "Themes", "ThemeManager.cs");
        var source = File.ReadAllText(path);
        Assert.Contains("public static IReadOnlyDictionary<string, string> GetPaletteHex(bool dark)", source);
        Assert.Equal(29, LoadPalette(true).Count);
        Assert.Equal(29, LoadPalette(false).Count);
    }
}
