using System.Runtime.Versioning;
using System.Windows.Forms;
using System.Drawing;

namespace CafManagerConection.Terminal;

/// <summary>Dibuja el menú contextual del terminal con sus mismos colores.</summary>
[SupportedOSPlatform("windows")]
internal sealed class MenuOscuro : ToolStripProfessionalRenderer
{
    public MenuOscuro(TerminalPalette paleta)
        : base(new Colores(paleta))
    {
        Paleta = paleta;
    }

    private TerminalPalette Paleta { get; }

    /// <summary>Pinta el texto de cada ítem con la letra de la paleta; el de los deshabilitados, apagado.</summary>
    /// <param name="e">El ítem y dónde pintarlo.</param>
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item?.Enabled == false
            ? TerminalPalette.Mezclar(Paleta.Foreground, Paleta.Background, 0.55)
            : Paleta.Foreground;

        base.OnRenderItemText(e);
    }

    /// <summary>Los colores del menú, sacados de la paleta del terminal.</summary>
    /// <param name="paleta">La paleta del tema activo.</param>
    private sealed class Colores(TerminalPalette paleta) : ProfessionalColorTable
    {
        private Color Fondo => paleta.Background;

        private Color Realce => TerminalPalette.Mezclar(paleta.Background, paleta.Foreground, 0.22);

        private Color Borde => TerminalPalette.Mezclar(paleta.Background, paleta.Foreground, 0.35);

        public override Color ToolStripDropDownBackground => Fondo;

        public override Color ImageMarginGradientBegin => Fondo;

        public override Color ImageMarginGradientMiddle => Fondo;

        public override Color ImageMarginGradientEnd => Fondo;

        public override Color MenuBorder => Borde;

        public override Color MenuItemBorder => Realce;

        public override Color MenuItemSelected => Realce;

        public override Color MenuItemSelectedGradientBegin => Realce;

        public override Color MenuItemSelectedGradientEnd => Realce;

        public override Color MenuItemPressedGradientBegin => Fondo;

        public override Color MenuItemPressedGradientMiddle => Fondo;

        public override Color MenuItemPressedGradientEnd => Fondo;

        public override Color SeparatorDark => Borde;

        public override Color SeparatorLight => Borde;
    }
}
