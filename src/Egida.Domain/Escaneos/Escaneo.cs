using Egida.Domain.Comun;

namespace Egida.Domain.Escaneos;

public enum EstadoEscaneo
{
    Pendiente,
    EnCurso,
    Terminado,
    Fallido,
}

/// <summary>Perfil de escaneo: Rapido (por defecto, ZAP principal) o Completo (carril opcional, ZAP propio).</summary>
public enum PerfilEscaneo
{
    Rapido,
    Completo,
}

public static class MotivosFallo
{
    public const string TiempoExcedido = "Tiempo excedido";
    public const string Interrumpido = "Interrumpido";
    public const string ObjetivoNoDisponible = "Objetivo no disponible";
    public const string ObjetivoNoAutorizado = "Objetivo ya no autorizado";
    public const string PerfilNoDisponible = "Perfil de escaneo no disponible";
}

/// <summary>Máquina de estados: Pendiente → EnCurso → Terminado | Fallido (ver data-model.md).</summary>
public class Escaneo
{
    public Guid Id { get; private set; }
    public Guid ActivoId { get; private set; }
    public Guid SolicitadoPorId { get; private set; }
    public EstadoEscaneo Estado { get; private set; }
    public PerfilEscaneo Perfil { get; private set; }
    public DateTimeOffset SolicitadoEn { get; private set; }
    public DateTimeOffset? IniciadoEn { get; private set; }
    public DateTimeOffset? FinalizadoEn { get; private set; }
    public string? MotivoFallo { get; private set; }
    public int TotalHallazgos { get; private set; }

    // Progreso por fases (lo escribe el Worker mientras el escaneo está EnCurso).
    public FaseEscaneo? FaseActual { get; private set; }
    public int? ProgresoFase { get; private set; }
    public int ProgresoGlobal { get; private set; }
    public int? UrlsDescubiertas { get; private set; }
    public DateTimeOffset? FaseIniciadaEn { get; private set; }
    public FaseEscaneo? FaseFallo { get; private set; }

    /// <summary>Fases que no aplican a este escaneo (<see cref="FasesEscaneo.Serializar"/>); null si no se planificó.</summary>
    public string? FasesOmitidas { get; private set; }

    private Escaneo() { }

    public Escaneo(Guid activoId, Guid solicitadoPorId, DateTimeOffset ahora, PerfilEscaneo perfil = PerfilEscaneo.Rapido)
    {
        if (!Enum.IsDefined(perfil))
            throw new ExcepcionDominio("validacion", "Perfil de escaneo no válido.");
        Id = Guid.CreateVersion7();
        Perfil = perfil;
        ActivoId = activoId;
        SolicitadoPorId = solicitadoPorId;
        Estado = EstadoEscaneo.Pendiente;
        SolicitadoEn = ahora;
    }

    public bool EsFinal => Estado is EstadoEscaneo.Terminado or EstadoEscaneo.Fallido;

    public void Iniciar(DateTimeOffset ahora)
    {
        if (Estado != EstadoEscaneo.Pendiente)
            throw new ExcepcionDominio("transicion_invalida", $"No se puede iniciar un escaneo en estado {Estado}.");
        Estado = EstadoEscaneo.EnCurso;
        IniciadoEn = ahora;
    }

    public void Terminar(int totalHallazgos, DateTimeOffset ahora)
    {
        if (Estado != EstadoEscaneo.EnCurso)
            throw new ExcepcionDominio("transicion_invalida", $"No se puede terminar un escaneo en estado {Estado}.");
        ArgumentOutOfRangeException.ThrowIfNegative(totalHallazgos);
        Estado = EstadoEscaneo.Terminado;
        TotalHallazgos = totalHallazgos;
        FinalizadoEn = ahora;
        FaseActual = null;
        ProgresoFase = null;
        ProgresoGlobal = 100;
    }

    public void Fallar(string motivo, DateTimeOffset ahora)
    {
        if (EsFinal)
            throw new ExcepcionDominio("transicion_invalida", $"El escaneo ya está en estado final {Estado}.");
        if (string.IsNullOrWhiteSpace(motivo))
            throw new ExcepcionDominio("validacion", "Un escaneo fallido requiere un motivo.");
        Estado = EstadoEscaneo.Fallido;
        MotivoFallo = motivo.Length <= 500 ? motivo : motivo[..500];
        FinalizadoEn = ahora;
        FaseFallo = FaseActual;
        FaseActual = null;
        ProgresoFase = null;
    }

    /// <summary>Fija las fases que no aplican (sin login configurado, sin spider AJAX o sin escaneo activo).</summary>
    public void PlanificarFases(IEnumerable<FaseEscaneo> omitidas)
    {
        if (Estado != EstadoEscaneo.EnCurso)
            throw new ExcepcionDominio("transicion_invalida", $"No se pueden planificar fases en estado {Estado}.");
        FasesOmitidas = FasesEscaneo.Serializar(omitidas.Where(FasesEscaneo.EsOpcional));
    }

    /// <summary>
    /// Registra el avance (solo EnCurso). Las fases avanzan en orden, nunca retroceden ni entran en una omitida;
    /// el progreso global es monótono y llega a 100 solo al terminar. Devuelve true si algo cambió.
    /// </summary>
    public bool RegistrarProgreso(FaseEscaneo fase, int? progresoFase, int progresoGlobal, int? urlsDescubiertas,
        DateTimeOffset ahora)
    {
        if (Estado != EstadoEscaneo.EnCurso)
            throw new ExcepcionDominio("transicion_invalida", $"No se registra progreso en estado {Estado}.");
        if (!Enum.IsDefined(fase))
            throw new ExcepcionDominio("validacion", "Fase de escaneo no válida.");
        if (FaseActual is { } actual && fase < actual)
            throw new ExcepcionDominio("transicion_invalida", $"La fase {fase} es anterior a la actual ({actual}).");
        if (FasesEscaneo.Leer(FasesOmitidas).Contains(fase))
            throw new ExcepcionDominio("transicion_invalida", $"La fase {fase} está omitida en este escaneo.");

        var cambio = false;
        if (FaseActual != fase)
        {
            FaseActual = fase;
            FaseIniciadaEn = ahora;
            cambio = true;
        }
        int? pf = progresoFase is { } p ? Math.Clamp(p, 0, 100) : null;
        if (pf != ProgresoFase)
        {
            ProgresoFase = pf;
            cambio = true;
        }
        var global = Math.Max(ProgresoGlobal, Math.Clamp(progresoGlobal, 0, 99));
        if (global != ProgresoGlobal)
        {
            ProgresoGlobal = global;
            cambio = true;
        }
        if (urlsDescubiertas is { } u && u > (UrlsDescubiertas ?? -1) && u >= 0)
        {
            UrlsDescubiertas = u;
            cambio = true;
        }
        return cambio;
    }
}
