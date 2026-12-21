using System.Drawing.Drawing2D;

namespace CafManagerConection.Terminal;

/// <summary>
/// Dibuja a mano las líneas de recuadro y los bloques, como xterm y PuTTY: con el glifo de la fuente
/// quedan huecos entre filas (el glifo no llena el alto de la celda) y los paneles de mc, htop o
/// dialog se ven cortados.
/// </summary>
internal static class DibujoDeCaja
{
    // Trazo por lado: 0 nada, 1 fino, 2 grueso, 3 doble. Orden: arriba, derecha, abajo, izquierda.
    private static readonly Dictionary<char, (byte Arriba, byte Derecha, byte Abajo, byte Izquierda)> Lineas = new()
    {
        ['─'] = (0, 1, 0, 1), ['━'] = (0, 2, 0, 2), ['│'] = (1, 0, 1, 0), ['┃'] = (2, 0, 2, 0),
        ['┌'] = (0, 1, 1, 0), ['┏'] = (0, 2, 2, 0), ['┐'] = (0, 0, 1, 1), ['┓'] = (0, 0, 2, 2),
        ['└'] = (1, 1, 0, 0), ['┗'] = (2, 2, 0, 0), ['┘'] = (1, 0, 0, 1), ['┛'] = (2, 0, 0, 2),
        ['├'] = (1, 1, 1, 0), ['┣'] = (2, 2, 2, 0), ['┤'] = (1, 0, 1, 1), ['┫'] = (2, 0, 2, 2),
        ['┬'] = (0, 1, 1, 1), ['┳'] = (0, 2, 2, 2), ['┴'] = (1, 1, 0, 1), ['┻'] = (2, 2, 0, 2),
        ['┼'] = (1, 1, 1, 1), ['╋'] = (2, 2, 2, 2),
        ['╭'] = (0, 1, 1, 0), ['╮'] = (0, 0, 1, 1), ['╯'] = (1, 0, 0, 1), ['╰'] = (1, 1, 0, 0),
        ['╴'] = (0, 0, 0, 1), ['╵'] = (1, 0, 0, 0), ['╶'] = (0, 1, 0, 0), ['╷'] = (0, 0, 1, 0),
        ['═'] = (0, 3, 0, 3), ['║'] = (3, 0, 3, 0),
        ['╔'] = (0, 3, 3, 0), ['╗'] = (0, 0, 3, 3), ['╚'] = (3, 3, 0, 0), ['╝'] = (3, 0, 0, 3),
        ['╠'] = (3, 3, 3, 0), ['╣'] = (3, 0, 3, 3), ['╦'] = (0, 3, 3, 3), ['╩'] = (3, 3, 0, 3),
        ['╬'] = (3, 3, 3, 3),
        ['╒'] = (0, 3, 1, 0), ['╓'] = (0, 1, 3, 0), ['╕'] = (0, 0, 1, 3), ['╖'] = (0, 0, 3, 1),
        ['╘'] = (1, 3, 0, 0), ['╙'] = (3, 1, 0, 0), ['╛'] = (1, 0, 0, 3), ['╜'] = (3, 0, 0, 1),
        ['╞'] = (1, 3, 1, 0), ['╟'] = (3, 1, 3, 0), ['╡'] = (1, 0, 1, 3), ['╢'] = (3, 0, 3, 1),
        ['╤'] = (0, 3, 1, 3), ['╥'] = (0, 1, 3, 1), ['╧'] = (1, 3, 0, 3), ['╨'] = (3, 1, 0, 1),
        ['╪'] = (1, 3, 1, 3), ['╫'] = (3, 1, 3, 1),
    };

    /// <summary>Si el carácter es de recuadro o bloque, lo dibuja y devuelve <c>true</c>.</summary>
    public static bool Dibujar(Graphics g, char c, Rectangle r, Color tinta)
    {
        if (c is < '\u2500' or > '\u259F')
        {
            return false;
        }

        if (Lineas.TryGetValue(c, out var lados))
        {
            DibujarLineas(g, r, lados, tinta);
            return true;
        }

        return DibujarBloque(g, c, r, tinta);
    }

    private static void DibujarLineas(Graphics g, Rectangle r, (byte Arriba, byte Derecha, byte Abajo, byte Izquierda) l, Color tinta)
    {
        var fino = Math.Max(1, r.Height / 16);
        var grueso = Math.Max(fino + 1, r.Height / 8);
        var separacion = Math.Max(fino + 1, r.Width / 4);

        var cx = r.X + ((r.Width - fino) / 2);
        var cy = r.Y + ((r.Height - fino) / 2);

        using var brush = new SolidBrush(tinta);
        var antes = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.None;

        // Horizontales: van de borde a centro (o de centro a borde) y se pisan en el medio.
        Horizontal(l.Izquierda, r.X, cx + fino);
        Horizontal(l.Derecha, cx, r.Right);
        Vertical(l.Arriba, r.Y, cy + fino);
        Vertical(l.Abajo, cy, r.Bottom);

        g.SmoothingMode = antes;

        void Horizontal(byte trazo, int x0, int x1)
        {
            switch (trazo)
            {
                case 1:
                    g.FillRectangle(brush, x0, cy, x1 - x0, fino);
                    break;

                case 2:
                    g.FillRectangle(brush, x0, cy - ((grueso - fino) / 2), x1 - x0, grueso);
                    break;

                case 3:
                    g.FillRectangle(brush, x0, cy - (separacion / 2), x1 - x0, fino);
                    g.FillRectangle(brush, x0, cy + (separacion / 2), x1 - x0, fino);
                    break;
            }
        }

        void Vertical(byte trazo, int y0, int y1)
        {
            switch (trazo)
            {
                case 1:
                    g.FillRectangle(brush, cx, y0, fino, y1 - y0);
                    break;

                case 2:
                    g.FillRectangle(brush, cx - ((grueso - fino) / 2), y0, grueso, y1 - y0);
                    break;

                case 3:
                    g.FillRectangle(brush, cx - (separacion / 2), y0, fino, y1 - y0);
                    g.FillRectangle(brush, cx + (separacion / 2), y0, fino, y1 - y0);
                    break;
            }
        }
    }

    private static bool DibujarBloque(Graphics g, char c, Rectangle r, Color tinta)
    {
        Rectangle? area = c switch
        {
            '█' => r,
            '▀' => new Rectangle(r.X, r.Y, r.Width, r.Height / 2),
            '▌' => new Rectangle(r.X, r.Y, r.Width / 2, r.Height),
            '▐' => new Rectangle(r.X + (r.Width / 2), r.Y, r.Width - (r.Width / 2), r.Height),
            '▔' => new Rectangle(r.X, r.Y, r.Width, Math.Max(1, r.Height / 8)),
            '▕' => new Rectangle(r.Right - Math.Max(1, r.Width / 8), r.Y, Math.Max(1, r.Width / 8), r.Height),
            >= '▁' and <= '▇' => Inferior(c - '▁' + 1),
            >= '▉' and <= '▏' => new Rectangle(r.X, r.Y, Math.Max(1, r.Width * ('▏' - c + 1) / 8), r.Height),
            _ => null,
        };

        if (area is { } a)
        {
            using var brush = new SolidBrush(tinta);
            g.FillRectangle(brush, a);
            return true;
        }

        var alfa = c switch
        {
            '░' => 64,
            '▒' => 128,
            '▓' => 192,
            _ => 0,
        };

        if (alfa == 0)
        {
            return false;
        }

        using (var sombra = new SolidBrush(Color.FromArgb(alfa, tinta)))
        {
            g.FillRectangle(sombra, r);
        }

        return true;

        Rectangle Inferior(int octavos)
        {
            var alto = Math.Max(1, r.Height * octavos / 8);
            return new Rectangle(r.X, r.Bottom - alto, r.Width, alto);
        }
    }
}
