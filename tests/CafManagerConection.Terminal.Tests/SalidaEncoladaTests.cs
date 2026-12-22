using System.Text;
using CafManagerConection.Terminal;

namespace CafManagerConection.Terminal.Tests;

/// <summary>La salida del servidor se procesa siempre en el hilo que creó el control, en orden y por tandas.</summary>
public sealed class SalidaEncoladaTests
{
    private const string PedidoDeEstado = "\u001b[5n";

    private static void EnSta(Action<TerminalControl> accion)
    {
        Exception? fallo = null;

        var hilo = new Thread(() =>
        {
            try
            {
                using var terminal = new TerminalControl();
                accion(terminal);
            }
            catch (Exception ex)
            {
                fallo = ex;
            }
        });

        hilo.SetApartmentState(ApartmentState.STA);
        hilo.Start();

        Assert.True(hilo.Join(TimeSpan.FromSeconds(60)), "El hilo STA no terminó.");

        if (fallo is not null)
        {
            throw new Xunit.Sdk.XunitException($"{fallo.GetType().Name}: {fallo.Message}");
        }
    }

    private static void EscribirDesdeOtroHilo(TerminalControl terminal, string texto)
    {
        Exception? fallo = null;

        var hilo = new Thread(() =>
        {
            try
            {
                terminal.Write(Encoding.UTF8.GetBytes(texto));
            }
            catch (Exception ex)
            {
                fallo = ex;
            }
        });

        hilo.Start();

        Assert.True(hilo.Join(TimeSpan.FromSeconds(30)), "El hilo escritor no terminó.");
        Assert.Null(fallo);
    }

    private static string[] LineasConTexto(TerminalControl terminal) =>
        terminal.LineasEnPantalla
            .Select(linea => linea.TrimEnd())
            .Where(linea => linea.Length > 0)
            .ToArray();

    [Fact]
    public void La_salida_de_otro_hilo_no_se_procesa_en_ese_hilo()
    {
        EnSta(terminal =>
        {
            var publicadas = new Queue<Action>();
            var hilosDeProceso = new List<int>();
            terminal.PublicarEnElHiloCreador = publicadas.Enqueue;
            terminal.UserInput += (_, _) => hilosDeProceso.Add(Environment.CurrentManagedThreadId);

            EscribirDesdeOtroHilo(terminal, PedidoDeEstado);

            Assert.Empty(hilosDeProceso);
            Assert.Single(publicadas);

            publicadas.Dequeue()();

            Assert.Single(hilosDeProceso);
            Assert.Equal(Environment.CurrentManagedThreadId, hilosDeProceso[0]);
        });
    }

    [Fact]
    public void Sin_handle_la_salida_de_otro_hilo_llega_al_hilo_creador()
    {
        EnSta(terminal =>
        {
            Assert.False(terminal.IsHandleCreated);

            var hilosDeProceso = new List<int>();
            terminal.UserInput += (_, _) => hilosDeProceso.Add(Environment.CurrentManagedThreadId);

            EscribirDesdeOtroHilo(terminal, PedidoDeEstado);

            var limite = DateTime.UtcNow.AddSeconds(20);

            while (hilosDeProceso.Count == 0 && DateTime.UtcNow < limite)
            {
                Application.DoEvents();
                Thread.Sleep(5);
            }

            Assert.Single(hilosDeProceso);
            Assert.Equal(Environment.CurrentManagedThreadId, hilosDeProceso[0]);
        });
    }

    [Fact]
    public void Varias_escrituras_de_otro_hilo_publican_un_solo_drenaje()
    {
        EnSta(terminal =>
        {
            var publicadas = new Queue<Action>();
            terminal.PublicarEnElHiloCreador = publicadas.Enqueue;

            EscribirDesdeOtroHilo(terminal, "uno\r\n");
            EscribirDesdeOtroHilo(terminal, "dos\r\n");
            EscribirDesdeOtroHilo(terminal, "tres\r\n");

            Assert.Single(publicadas);

            publicadas.Dequeue()();

            Assert.Equal(new[] { "uno", "dos", "tres" }, LineasConTexto(terminal));
        });
    }

    [Fact]
    public void Lo_escrito_desde_el_hilo_creador_queda_detras_de_lo_ya_encolado()
    {
        EnSta(terminal =>
        {
            var publicadas = new Queue<Action>();
            terminal.PublicarEnElHiloCreador = publicadas.Enqueue;

            EscribirDesdeOtroHilo(terminal, "uno\r\n");
            terminal.Write(Encoding.UTF8.GetBytes("dos\r\n"));

            Assert.Equal(new[] { "uno", "dos" }, LineasConTexto(terminal));

            publicadas.Dequeue()();

            Assert.Equal(new[] { "uno", "dos" }, LineasConTexto(terminal));
        });
    }

    [Fact]
    public void Con_la_cola_vacia_lo_escrito_desde_el_hilo_creador_se_ve_al_retornar()
    {
        EnSta(terminal =>
        {
            terminal.Write(Encoding.UTF8.GetBytes("hola"));

            Assert.Equal(new[] { "hola" }, LineasConTexto(terminal));
        });
    }

    [Fact]
    public void Una_tanda_que_agota_su_presupuesto_cede_y_sigue_en_orden()
    {
        EnSta(terminal =>
        {
            var publicadas = new Queue<Action>();
            var ahora = TimeSpan.Zero;
            terminal.PublicarEnElHiloCreador = publicadas.Enqueue;
            terminal.Reloj = () => ahora += TerminalControl.PresupuestoDeTanda;

            EscribirDesdeOtroHilo(terminal, "uno\r\n");
            EscribirDesdeOtroHilo(terminal, "dos\r\n");
            EscribirDesdeOtroHilo(terminal, "tres\r\n");

            Assert.True(terminal.DrenarTanda());
            Assert.Equal(new[] { "uno" }, LineasConTexto(terminal));

            Assert.True(terminal.DrenarTanda());
            Assert.Equal(new[] { "uno", "dos" }, LineasConTexto(terminal));

            Assert.False(terminal.DrenarTanda());
            Assert.Equal(new[] { "uno", "dos", "tres" }, LineasConTexto(terminal));
        });
    }

    [Fact]
    public void Con_la_cola_vaciada_el_siguiente_trozo_vuelve_a_publicar_un_drenaje()
    {
        EnSta(terminal =>
        {
            var publicadas = new Queue<Action>();
            terminal.PublicarEnElHiloCreador = publicadas.Enqueue;

            EscribirDesdeOtroHilo(terminal, "uno\r\n");
            Assert.False(terminal.DrenarTanda());
            Assert.Single(publicadas);

            EscribirDesdeOtroHilo(terminal, "dos\r\n");

            Assert.Equal(2, publicadas.Count);
        });
    }

    [Fact]
    public void Escribir_en_un_control_liberado_desde_otro_hilo_no_lanza()
    {
        TerminalControl? liberado = null;

        EnSta(terminal => liberado = terminal);

        Assert.NotNull(liberado);

        EscribirDesdeOtroHilo(liberado, PedidoDeEstado);
    }
}
