using System.Text;
using System.Windows.Forms;

namespace CafManagerConection.Terminal;

/// <summary>Traduce las teclas de Windows a las secuencias que espera un servidor Unix, como xterm.</summary>
public static class KeyboardMapper
{
    /// <summary>Si una tecla con sus modificadoras se manda al servidor: Alt+F4 se queda para cerrar la ventana, Alt con el numérico arma los códigos Alt+0233 de Windows y una modificadora sola no manda nada.</summary>
    /// <param name="tecla">La tecla apretada.</param>
    /// <param name="control">Si Ctrl está apretada.</param>
    /// <param name="alt">Si Alt está apretada.</param>
    /// <param name="shift">Si Shift está apretada.</param>
    public static bool DebeIrAlServidor(Keys tecla, bool control, bool alt, bool shift) =>
        tecla is not (Keys.Menu or Keys.ShiftKey or Keys.ControlKey or Keys.LMenu or Keys.RMenu)
        && !(alt && !control && !shift && tecla == Keys.F4)
        && !(alt && tecla is >= Keys.NumPad0 and <= Keys.Divide);

    /// <summary>Bytes a enviar, o <c>null</c> si la tecla no genera nada por sí sola.</summary>
    public static byte[]? Map(
        Keys keyCode, bool control, bool alt, bool shift, bool applicationCursor, bool applicationKeypad = false)
    {
        if (applicationKeypad && !control && !alt && TecladoNumericoDeAplicacion(keyCode) is { } numerico)
        {
            return Encoding.ASCII.GetBytes(numerico);
        }

        // Parámetro de modificadoras de xterm: 1 + Shift(1) + Alt(2) + Ctrl(4).
        var mod = 1 + (shift ? 1 : 0) + (alt ? 2 : 0) + (control ? 4 : 0);

        string? texto = keyCode switch
        {
            Keys.Up => Cursor('A'),
            Keys.Down => Cursor('B'),
            Keys.Right => Cursor('C'),
            Keys.Left => Cursor('D'),
            Keys.Home => Cursor('H'),
            Keys.End => Cursor('F'),

            Keys.Insert => Tilde(2),
            Keys.Delete => Tilde(3),
            Keys.PageUp => Tilde(5),
            Keys.PageDown => Tilde(6),

            Keys.F1 => Ss3('P'),
            Keys.F2 => Ss3('Q'),
            Keys.F3 => Ss3('R'),
            Keys.F4 => Ss3('S'),
            Keys.F5 => Tilde(15),
            Keys.F6 => Tilde(17),
            Keys.F7 => Tilde(18),
            Keys.F8 => Tilde(19),
            Keys.F9 => Tilde(20),
            Keys.F10 => Tilde(21),
            Keys.F11 => Tilde(23),
            Keys.F12 => Tilde(24),

            // Ctrl+Retroceso borra la palabra en readline (^H); Alt+Retroceso es Meta-DEL.
            Keys.Back when control => alt ? "\x1b\b" : "\b",
            Keys.Back => alt ? "\x1b\x7f" : "\x7f",

            Keys.Tab when shift => "\x1b[Z",
            Keys.Tab when alt => "\x1b\t",
            Keys.Tab => "\t",
            Keys.Enter when alt => "\x1b\r",
            Keys.Enter => "\r",
            Keys.Escape when alt => "\x1b\x1b",
            Keys.Escape => "\x1b",

            _ => null,
        };

        if (texto is not null)
        {
            return Encoding.ASCII.GetBytes(texto);
        }

        // Ctrl+Alt es también AltGr: no se le roba la tecla, que puede componer un carácter (@ en el teclado latinoamericano).
        if (control && !alt && keyCode is >= Keys.A and <= Keys.Z)
        {
            return [(byte)(keyCode - Keys.A + 1)];
        }

        if (control && !alt)
        {
            var especial = keyCode switch
            {
                Keys.Space or Keys.D2 => (byte)0,
                Keys.OemOpenBrackets or Keys.D3 => (byte)27,
                Keys.OemBackslash or Keys.Oem5 or Keys.D4 => (byte)28,
                Keys.OemCloseBrackets or Keys.Oem6 or Keys.D5 => (byte)29,
                Keys.D6 => (byte)30,
                Keys.Oem2 or Keys.D7 => (byte)31,
                Keys.D8 => (byte)127,
                _ => (byte?)null,
            };

            if (especial is { } b)
            {
                return [b];
            }
        }

        return null;

        string Cursor(char final) =>
            mod > 1 ? $"\x1b[1;{mod}{final}"
            : applicationCursor ? $"\x1bO{final}"
            : $"\x1b[{final}";

        string Tilde(int numero) =>
            mod > 1 ? $"\x1b[{numero};{mod}~" : $"\x1b[{numero}~";

        string Ss3(char final) =>
            mod > 1 ? $"\x1b[1;{mod}{final}" : $"\x1bO{final}";
    }

    // DECKPAM manda SS3: ESC O p..y son los dígitos 0..9, n el separador decimal, j k m o los operadores.
    private static string? TecladoNumericoDeAplicacion(Keys keyCode) => keyCode switch
    {
        Keys.NumPad0 => "\x1bOp",
        Keys.NumPad1 => "\x1bOq",
        Keys.NumPad2 => "\x1bOr",
        Keys.NumPad3 => "\x1bOs",
        Keys.NumPad4 => "\x1bOt",
        Keys.NumPad5 => "\x1bOu",
        Keys.NumPad6 => "\x1bOv",
        Keys.NumPad7 => "\x1bOw",
        Keys.NumPad8 => "\x1bOx",
        Keys.NumPad9 => "\x1bOy",
        Keys.Decimal => "\x1bOn",
        Keys.Multiply => "\x1bOj",
        Keys.Add => "\x1bOk",
        Keys.Subtract => "\x1bOm",
        Keys.Divide => "\x1bOo",
        _ => null,
    };

    /// <summary>Texto tecleado normalmente. Alt actúa como Meta: antepone ESC.</summary>
    public static byte[] MapText(char c, bool alt) => MapText(c.ToString(), alt);

    /// <summary>Texto tecleado normalmente, en una cadena. Alt actúa como Meta: antepone ESC.</summary>
    /// <param name="texto">El texto tecleado.</param>
    /// <param name="alt">Si Alt estaba apretada.</param>
    /// <returns>Los bytes UTF-8 del texto, con ESC delante si <paramref name="alt"/> es true.</returns>
    public static byte[] MapText(string texto, bool alt)
    {
        var bytes = Encoding.UTF8.GetBytes(texto);

        if (!alt)
        {
            return bytes;
        }

        var conEscape = new byte[bytes.Length + 1];
        conEscape[0] = 0x1b;
        bytes.CopyTo(conEscape, 1);
        return conEscape;
    }

    /// <summary>Flechas para la rueda en la pantalla alternativa, cuando la aplicación no pidió el mouse: así less, man y vim se desplazan.</summary>
    public static byte[] FlechasDeRueda(bool arriba, int veces, bool applicationCursor)
    {
        var una = (applicationCursor ? "\x1bO" : "\x1b[") + (arriba ? 'A' : 'B');
        var sb = new StringBuilder();

        for (var i = 0; i < Math.Max(1, veces); i++)
        {
            sb.Append(una);
        }

        return Encoding.ASCII.GetBytes(sb.ToString());
    }
}
