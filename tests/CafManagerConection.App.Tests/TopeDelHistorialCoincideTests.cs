using CafManagerConection.Domain.Settings;
using CafManagerConection.Terminal;

namespace CafManagerConection.App.Tests;

/// <summary>Las preferencias y el búfer del terminal acotan el historial al mismo número.</summary>
public sealed class TopeDelHistorialCoincideTests
{
    [Fact]
    public void El_tope_de_las_preferencias_es_el_del_buffer() =>
        Assert.Equal(TerminalPreferences.MaximoDeHistorial, TerminalBuffer.MaximoDeHistorial);
}
