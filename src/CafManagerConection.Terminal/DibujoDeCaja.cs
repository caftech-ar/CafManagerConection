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
    /// <param name="g">Superficie de dibujo.</param>
    /// <param name="c">El carácter.</param>
    /// <param name="r">Celda que ocupa.</param>
    /// <param name="tinta">Color del trazo.</param>
    /// <param name="pincel">Da el pincel de cada color; el que llama lo conserva y lo libera.</param>
    /// <returns>Si el carácter era de recuadro o bloque y se dibujó.</returns>
    public static bool Dibujar(Graphics g, char c, Rectangle r, Color tinta, Func<Color, Brush> pincel)
    {
        if (c is < '\u2500' or > '\u259F')
        {
            return false;
        }

        if (Lineas.TryGetValue(c, out var lados))
        {
            DibujarLineas(g, r, lados, pincel(tinta));
            return true;
        }

        return DibujarBloque(g, c, r, tinta, pincel);
    }

    /// <summary>Dibuja los cuatro tramos de un carácter de recuadro; donde hay trazo doble, cada línea paralela termina contra la línea perpendicular que le toca.</summary>
    /// <param name="g">Superficie de dibujo.</param>
    /// <param name="r">Celda que ocupa el carácter.</param>
    /// <param name="l">Trazo de cada lado: 0 nada, 1 fino, 2 grueso, 3 doble.</param>
    /// <param name="brush">Pincel del trazo.</param>
    private static void DibujarLineas(Graphics g, Rectangle r, (byte Arriba, byte Derecha, byte Abajo, byte Izquierda) l, Brush brush)
    {
        var fino = Math.Max(1, r.Height / 16);
        var grueso = Math.Max(fino + 1, r.Height / 8);
        var mitad = Math.Max(fino + 1, r.Width / 4) / 2;

        var cx = r.X + ((r.Width - fino) / 2);
        var cy = r.Y + ((r.Height - fino) / 2);

        var arribaDoble = l.Arriba == 3;
        var abajoDoble = l.Abajo == 3;
        var izquierdaDoble = l.Izquierda == 3;
        var derechaDoble = l.Derecha == 3;

        var antes = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.None;

        Horizontal(l.Izquierda, -1);
        Horizontal(l.Derecha, 1);
        Vertical(l.Arriba, -1);
        Vertical(l.Abajo, 1);

        g.SmoothingMode = antes;

        int Encuentro(int centro, int sentido, bool dobleDeSuLado, bool dobleDelOtroLado) =>
            dobleDeSuLado ? centro + (sentido * mitad)
            : dobleDelOtroLado ? centro - (sentido * mitad)
            : centro;

        void Horizontal(byte trazo, int sentido)
        {
            void Linea(int y, int alto, int encuentro)
            {
                var (x0, x1) = sentido > 0 ? (encuentro, r.Right) : (r.X, encuentro + fino);
                g.FillRectangle(brush, x0, y, x1 - x0, alto);
            }

            var ambos = arribaDoble && abajoDoble;
            var alguno = arribaDoble || abajoDoble;

            switch (trazo)
            {
                case 1:
                    Linea(cy, fino, Encuentro(cx, sentido, ambos, alguno));
                    break;

                case 2:
                    Linea(cy - ((grueso - fino) / 2), grueso, Encuentro(cx, sentido, ambos, alguno));
                    break;

                case 3:
                    Linea(cy - mitad, fino, Encuentro(cx, sentido, arribaDoble, abajoDoble));
                    Linea(cy + mitad, fino, Encuentro(cx, sentido, abajoDoble, arribaDoble));
                    break;
            }
        }

        void Vertical(byte trazo, int sentido)
        {
            void Linea(int x, int ancho, int encuentro)
            {
                var (y0, y1) = sentido > 0 ? (encuentro, r.Bottom) : (r.Y, encuentro + fino);
                g.FillRectangle(brush, x, y0, ancho, y1 - y0);
            }

            var ambos = izquierdaDoble && derechaDoble;
            var alguno = izquierdaDoble || derechaDoble;

            switch (trazo)
            {
                case 1:
                    Linea(cx, fino, Encuentro(cy, sentido, ambos, alguno));
                    break;

                case 2:
                    Linea(cx - ((grueso - fino) / 2), grueso, Encuentro(cy, sentido, ambos, alguno));
                    break;

                case 3:
                    Linea(cx - mitad, fino, Encuentro(cy, sentido, izquierdaDoble, derechaDoble));
                    Linea(cx + mitad, fino, Encuentro(cy, sentido, derechaDoble, izquierdaDoble));
                    break;
            }
        }
    }

    /// <summary>Si el carácter es un bloque o una sombra, lo dibuja y devuelve <c>true</c>.</summary>
    /// <param name="g">Superficie de dibujo.</param>
    /// <param name="c">El carácter.</param>
    /// <param name="r">Celda que ocupa.</param>
    /// <param name="tinta">Color del relleno; las sombras lo usan con transparencia.</param>
    /// <param name="pincel">Da el pincel de cada color.</param>
    /// <returns>Si se dibujó.</returns>
    private static bool DibujarBloque(Graphics g, char c, Rectangle r, Color tinta, Func<Color, Brush> pincel)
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
            g.FillRectangle(pincel(tinta), a);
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

        g.FillRectangle(pincel(Color.FromArgb(alfa, tinta)), r);

        return true;

        Rectangle Inferior(int octavos)
        {
            var alto = Math.Max(1, r.Height * octavos / 8);
            return new Rectangle(r.X, r.Bottom - alto, r.Width, alto);
        }
    }
}
