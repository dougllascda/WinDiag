using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace WinDiag.App.Themes;

/// <summary>Modo de tema escolhido pelo usuário.</summary>
public enum ThemeMode
{
    /// <summary>Acompanha o tema de aplicativos do Windows (padrão).</summary>
    Auto,
    /// <summary>Sempre claro.</summary>
    Light,
    /// <summary>Sempre escuro.</summary>
    Dark
}

/// <summary>
/// Gerencia as paletas Claro/Escuro. Os pincéis são criados em código (não congelados), registrados em
/// <see cref="Application.Resources"/> e, na troca de tema, apenas a propriedade <c>Color</c> de cada um é
/// alterada: tudo que referencia a chave (StaticResource, DynamicResource ou <c>Ui.Res</c>) atualiza ao vivo.
/// A preferência fica em %AppData%\WinDiag\settings.json.
/// </summary>
public static class ThemeManager
{
    /// <summary>Atributo DWM (Windows 10 20H1 e posteriores/11) que pede barra de título escura.</summary>
    private const int DwmUseImmersiveDarkMode = 20;
    /// <summary>Valor antigo do mesmo atributo, usado em builds anteriores do Windows 10.</summary>
    private const int DwmUseImmersiveDarkModeOld = 19;

    /// <summary>P/Invoke documentado da Win32 (dwmapi) para escurecer ou clarear a barra de título; o retorno diferente de zero indica falha.</summary>
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    /// <summary>Chaves dos pincéis, na ordem das paletas.</summary>
    private static readonly string[] Keys =
    {
        "BgBrush", "SideBrush", "PanelBrush", "PanelAltBrush", "LineBrush", "TextBrush", "MutedBrush",
        "AccentBrush", "OkBrush", "InfoBrush", "WarnBrush", "BadBrush", "HoverBrush",
        "AccentHoverBrush", "OnAccentBrush", "BadgeTextBrush", "ChartGridBrush", "InputBrush",
        "BorderStrongBrush", "SelectedBrush", "RowAltBrush", "ScrollThumbBrush", "SwitchOffBrush",
        "KnobBrush", "OverlayBrush",
        "OkSoftBrush", "InfoSoftBrush", "WarnSoftBrush", "BadSoftBrush"
    };

    /// <summary>Cores do tema escuro, na mesma ordem de <see cref="Keys"/>; "#AARRGGBB" quando há transparência.</summary>
    private static readonly string[] DarkColors =
    {
        "#0C0C0E", "#09090B", "#131317", "#1A1A20", "#25252D", "#F4F4F5", "#A1A1AA",
        "#3B82F6", "#34D399", "#38BDF8", "#FBBF24", "#F87171", "#202028",
        "#60A5FA", "#09090B", "#09090B", "#23232B", "#0F0F13",
        "#343440", "#1D273B", "#101014", "#32323C", "#2E2E38",
        "#F4F4F5", "#CC09090B",
        "#1F34D399", "#1F38BDF8", "#24FBBF24", "#24F87171"
    };

    /// <summary>Cores do tema claro, na mesma ordem de <see cref="Keys"/>.</summary>
    private static readonly string[] LightColors =
    {
        "#FAFAFB", "#F3F3F5", "#FFFFFF", "#F4F4F6", "#E4E4E7", "#09090B", "#52525B",
        "#1D4ED8", "#15803D", "#0369A1", "#9A3412", "#B91C1C", "#ECECEF",
        "#1E40AF", "#FFFFFF", "#FFFFFF", "#E4E4E7", "#FFFFFF",
        "#D4D4D8", "#E6EEFD", "#F9F9FB", "#C8C8D0", "#D4D4D8",
        "#FFFFFF", "#CCFAFAFB",
        "#1815803D", "#180369A1", "#189A3412", "#18B91C1C"
    };

    /// <summary>Pincéis vivos por chave. Ficam mutáveis (nunca congelados) para que a troca de tema altere só a cor e todos os controles atualizem ao vivo.</summary>
    private static readonly Dictionary<string, SolidColorBrush> Palette = new();
    /// <summary>Janelas registradas; referências fracas para não impedir que janelas fechadas sejam coletadas.</summary>
    private static readonly List<WeakReference<Window>> Tracked = new();
    /// <summary>Garante que <see cref="Initialize"/> rode uma única vez.</summary>
    private static bool _initialized;
    /// <summary>Cache do ícone (congelado, pode ser compartilhado entre janelas).</summary>
    private static ImageSource? _icon;

    /// <summary>Modo escolhido (Automático, Claro ou Escuro).</summary>
    public static ThemeMode Mode { get; private set; } = ThemeMode.Auto;

    /// <summary>Verdadeiro quando o tema efetivo (resolvido) é o escuro.</summary>
    public static bool IsDark { get; private set; } = true;

    /// <summary>Disparado depois que as cores mudam (modo ou tema do sistema).</summary>
    public static event Action? Changed;

    /// <summary>Ícone do aplicativo para as janelas (carregado de Assets\WinDiag.ico); null se indisponível.</summary>
    public static ImageSource? AppIcon
    {
        get
        {
            if (_icon != null) return _icon;
            try
            {
                var f = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/WinDiag.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                f.Freeze();
                _icon = f;
            }
            catch { /* ícone é opcional */ }
            return _icon;
        }
    }

    /// <summary>
    /// Lê a preferência, cria os pincéis e aplica o tema efetivo. Deve ser chamado uma vez, antes de
    /// criar qualquer janela (evita o flash de tela branca).
    /// </summary>
    public static void Initialize()
    {
        if (_initialized) return;
        _initialized = true;
        Mode = LoadMode();
        IsDark = ResolveDark(Mode);

        var res = Application.Current.Resources;
        var colors = IsDark ? DarkColors : LightColors;
        for (int i = 0; i < Keys.Length; i++)
        {
            var b = new SolidColorBrush(Parse(colors[i]));
            Palette[Keys[i]] = b;
            res[Keys[i]] = b;
        }
        res["BgColor"] = Parse(colors[0]);

        try { SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged; } catch { }
        Application.Current.Exit += (_, _) =>
        {
            try { SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged; } catch { }
        };
    }

    /// <summary>Define o modo, salva a preferência e reaplica as cores.</summary>
    public static void SetMode(ThemeMode mode)
    {
        Mode = mode;
        SaveMode(mode);
        Apply();
    }

    /// <summary>
    /// Prepara uma janela: fundo/texto/fonte pelo tema, ícone, e barra de título clara/escura
    /// (acompanha as trocas de tema enquanto a janela existir).
    /// </summary>
    public static void Register(Window w)
    {
        w.SetResourceReference(Control.BackgroundProperty, "BgBrush");
        w.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        w.FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        w.UseLayoutRounding = true;
        var icon = AppIcon;
        if (icon != null) w.Icon = icon;

        lock (Tracked) Tracked.Add(new WeakReference<Window>(w));
        w.SourceInitialized += (_, _) => ApplyTitleBar(w);
        // Janela já criada (HWND existente): aplica já.
        if (new WindowInteropHelper(w).Handle != IntPtr.Zero) ApplyTitleBar(w);
    }

    /// <summary>Reaplica as cores do modo atual; se o tema efetivo não mudou, só avisa os ouvintes.</summary>
    private static void Apply()
    {
        bool dark = ResolveDark(Mode);
        if (dark == IsDark) { RaiseChanged(); return; }
        IsDark = dark;
        var colors = dark ? DarkColors : LightColors;
        var res = Application.Current.Resources;
        for (int i = 0; i < Keys.Length; i++)
        {
            var c = Parse(colors[i]);
            var b = Palette[Keys[i]];
            if (b.IsFrozen)
            {
                // Salvaguarda: um pincel congelado não aceita nova cor; troca o recurso (DynamicResource acompanha).
                b = new SolidColorBrush(c);
                Palette[Keys[i]] = b;
                res[Keys[i]] = b;
            }
            else b.Color = c;
        }
        res["BgColor"] = Parse(colors[0]);
        RaiseChanged();
    }

    /// <summary>Atualiza a barra de título das janelas vivas (descartando as coletadas) e notifica quem redesenha por conta própria.</summary>
    private static void RaiseChanged()
    {
        lock (Tracked)
        {
            Tracked.RemoveAll(r => !r.TryGetTarget(out _));
            foreach (var r in Tracked) if (r.TryGetTarget(out var w)) ApplyTitleBar(w);
        }
        Changed?.Invoke();
    }

    /// <summary>Reage a mudanças de preferência do Windows (tema dos aplicativos) quando o modo é Automático.</summary>
    private static void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (Mode != ThemeMode.Auto) return;
        // O evento chega em outra thread: volta para a thread da interface.
        Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (ResolveDark(Mode) != IsDark) Apply();
        }));
    }

    /// <summary>Aplica barra de título clara/escura via DWM; sem HWND ainda, o <c>SourceInitialized</c> chama de novo.</summary>
    private static void ApplyTitleBar(Window w)
    {
        try
        {
            var hwnd = new WindowInteropHelper(w).Handle;
            if (hwnd == IntPtr.Zero) return;
            int v = IsDark ? 1 : 0;
            // Windows 10 antigo usa o atributo 19; os atuais, o 20. Se ambos falharem, a barra fica padrão.
            if (DwmSetWindowAttribute(hwnd, DwmUseImmersiveDarkMode, ref v, sizeof(int)) != 0)
                _ = DwmSetWindowAttribute(hwnd, DwmUseImmersiveDarkModeOld, ref v, sizeof(int));
        }
        catch { /* barra de título é cosmética */ }
    }

    /// <summary>Resolve o modo para claro/escuro (Automático consulta o Windows).</summary>
    private static bool ResolveDark(ThemeMode mode) => mode switch
    {
        ThemeMode.Dark => true,
        ThemeMode.Light => false,
        _ => SystemUsesDark()
    };

    /// <summary>Lê AppsUseLightTheme; se não conseguir ler, assume escuro (evita o susto da tela branca).</summary>
    private static bool SystemUsesDark()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (k?.GetValue("AppsUseLightTheme") is int v) return v == 0;
        }
        catch { }
        return true;
    }

    /// <summary>Converte "#RRGGBB" ou "#AARRGGBB" em <see cref="Color"/>.</summary>
    private static Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    /// <summary>Retorna o mapa chave-cor hexadecimal da paleta escura ou clara.</summary>
    public static IReadOnlyDictionary<string, string> GetPaletteHex(bool dark)
    {
        var colors = dark ? DarkColors : LightColors;
        var map = new Dictionary<string, string>(Keys.Length, StringComparer.Ordinal);
        for (int i = 0; i < Keys.Length; i++) map[Keys[i]] = colors[i];
        return map;
    }

    // ---------- Preferência ----------

    /// <summary>Lê o modo salvo; valores inválidos ou falha de leitura caem em Automático.</summary>
    private static ThemeMode LoadMode()
    {
        try
        {
            var s = Prefs.Read().Theme?.ToString();
            if (Enum.TryParse<ThemeMode>(s, true, out var m) && Enum.IsDefined(m)) return m;
        }
        catch { /* leitura falhou: usa o padrão */ }
        return ThemeMode.Auto;
    }

    /// <summary>Grava o modo; <see cref="Prefs.Update"/> não grava se o arquivo estava ilegível.</summary>
    private static void SaveMode(ThemeMode mode) => Prefs.Update(p => p.Theme = mode.ToString());
}
