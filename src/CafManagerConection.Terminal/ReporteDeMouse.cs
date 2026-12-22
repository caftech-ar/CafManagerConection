using System.Text;

namespace CafManagerConection.Terminal;

/// <summary>Junta los giros de la rueda en muescas enteras: un touchpad manda fracciones de muesca y girar al revés descarta lo que había quedado.</summary>
internal sealed class AcumuladorDeRueda
{
    private const int Muesca = 120;

    private int _acumulado;

    /// <summary>Suma un giro y devuelve las muescas completas que se juntaron.</summary>
    /// <param name="delta">El giro, en las unidades de Windows: 120 por muesca, positivo hacia arriba.</param>
    /// <returns>Las muescas completas, positivas hacia arriba y negativas hacia abajo; el resto queda para el próximo giro.</returns>
    public int Sumar(int delta)
    {
        if (Math.Sign(delta) != Math.Sign(_acumulado))
        {
            _acumulado = 0;
        }

        _acumulado += delta;

        var muescas = _acumulado / Muesca;
        _acumulado -= muescas * Muesca;

        return muescas;
    }
}

/// <summary>Qué eventos del mouse pidió la aplicación remota.</summary>
public enum ModoDeMouse
{
    /// <summary>La aplicación no pidió ningún evento del mouse.</summary>
    Ninguno,

    /// <summary><c>?9</c>: sólo el clic, sin modificadoras.</summary>
    X10,

    /// <summary><c>?1000</c>: clic y suelte.</summary>
    Normal,

    /// <summary><c>?1002</c>: además, el arrastre con un botón apretado.</summary>
    Arrastre,

    /// <summary><c>?1003</c>: además, todo movimiento.</summary>
    Todo,
}

/// <summary>Cómo viajan las coordenadas.</summary>
public enum CodificacionDeMouse
{
    /// <summary>Un byte por valor, más 32: tope en la columna 223.</summary>
    X10,

    /// <summary><c>?1005</c>: como X10 pero en UTF-8.</summary>
    Utf8,

    /// <summary><c>?1006</c>: decimal, con suelte distinguible.</summary>
    Sgr,

    /// <summary><c>?1015</c>: decimal, al estilo urxvt.</summary>
    Urxvt,
}

/// <summary>Botón del mouse o giro de la rueda, con el código base que usa el reporte de xterm.</summary>
public enum BotonDeMouse
{
    /// <summary>El botón izquierdo.</summary>
    Izquierdo = 0,
    /// <summary>El botón del medio.</summary>
    Medio = 1,
    /// <summary>El botón derecho.</summary>
    Derecho = 2,
    /// <summary>Ningún botón: el movimiento sin botón apretado.</summary>
    Ninguno = 3,
    /// <summary>Giro de la rueda hacia arriba.</summary>
    RuedaArriba = 64,
    /// <summary>Giro de la rueda hacia abajo.</summary>
    RuedaAbajo = 65,
}

/// <summary>Qué le pasó al mouse: se apretó un botón, se soltó o se movió.</summary>
public enum EventoDeMouse
{
    /// <summary>Se apretó un botón o giró la rueda.</summary>
    Presion,
    /// <summary>Se soltó un botón.</summary>
    Suelte,
    /// <summary>Se movió el puntero.</summary>
    Movimiento,
}

/// <summary>Arma el reporte de mouse de xterm.</summary>
public static class ReporteDeMouse
{
    /// <summary>Arma el reporte de un evento de mouse en la codificación que pidió la aplicación.</summary>
    /// <param name="modo">Qué eventos pidió reportar la aplicación.</param>
    /// <param name="codificacion">Cómo pidió que se codifiquen las coordenadas.</param>
    /// <param name="evento">Pulsación, suelte o movimiento.</param>
    /// <param name="boton">El botón, o la rueda.</param>
    /// <param name="columna">Columna, desde 0.</param>
    /// <param name="fila">Fila, desde 0.</param>
    /// <param name="shift">Si Shift estaba apretada.</param>
    /// <param name="alt">Si Alt estaba apretada.</param>
    /// <param name="control">Si Ctrl estaba apretada.</param>
    /// <returns>Los bytes a mandar, o <c>null</c> si el modo activo no reporta ese evento.</returns>
    public static byte[]? Armar(
        ModoDeMouse modo, CodificacionDeMouse codificacion, EventoDeMouse evento, BotonDeMouse boton,
        int columna, int fila, bool shift, bool alt, bool control)
    {
        if (modo == ModoDeMouse.Ninguno)
        {
            return null;
        }

        var esRueda = boton is BotonDeMouse.RuedaArriba or BotonDeMouse.RuedaAbajo;

        switch (evento)
        {
            case EventoDeMouse.Suelte when modo == ModoDeMouse.X10 || esRueda:
                return null;

            case EventoDeMouse.Movimiento when modo is ModoDeMouse.X10 or ModoDeMouse.Normal:
                return null;

            case EventoDeMouse.Movimiento when modo == ModoDeMouse.Arrastre && boton == BotonDeMouse.Ninguno:
                return null;
        }

        var codigo = (int)boton;

        if (evento == EventoDeMouse.Suelte && codificacion != CodificacionDeMouse.Sgr)
        {
            codigo = 3;
        }

        if (evento == EventoDeMouse.Movimiento)
        {
            codigo += 32;
        }

        if (modo != ModoDeMouse.X10)
        {
            if (shift) { codigo += 4; }
            if (alt) { codigo += 8; }
            if (control) { codigo += 16; }
        }

        var x = Math.Max(0, columna) + 1;
        var y = Math.Max(0, fila) + 1;

        switch (codificacion)
        {
            case CodificacionDeMouse.Sgr:
                return Encoding.ASCII.GetBytes(
                    $"\x1b[<{codigo};{x};{y}{(evento == EventoDeMouse.Suelte ? 'm' : 'M')}");

            case CodificacionDeMouse.Urxvt:
                return Encoding.ASCII.GetBytes($"\x1b[{codigo + 32};{x};{y}M");

            case CodificacionDeMouse.Utf8:
                {
                    var sb = new StringBuilder("\x1b[M");
                    sb.Append((char)(codigo + 32));
                    sb.Append((char)Math.Min(x + 32, 2047));
                    sb.Append((char)Math.Min(y + 32, 2047));
                    return Encoding.UTF8.GetBytes(sb.ToString());
                }

            default:
                // Fuera de 223 el byte no entra: xterm no reporta, y mandar basura confunde a la aplicación.
                if (x > 223 || y > 223)
                {
                    return null;
                }

                return [0x1b, (byte)'[', (byte)'M', (byte)(codigo + 32), (byte)(x + 32), (byte)(y + 32)];
        }
    }
}
