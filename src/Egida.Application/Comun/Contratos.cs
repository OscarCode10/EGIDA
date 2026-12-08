namespace Egida.Application.Comun;

// DTO de la API REST (contracts/api-rest.md). Se serializan en camelCase.

public sealed record UsuarioDto(Guid Id, string Nombre, string Correo, string Rol);

public sealed record RespuestaLogin(string Token, DateTimeOffset ExpiraEn, UsuarioDto Usuario);

public sealed record ObjetivoDto(string Nombre, string Url);

public sealed record PersonaDto(Guid Id, string Nombre);

public sealed record UltimoEscaneoDto(Guid Id, string Estado, DateTimeOffset? FinalizadoEn);

public sealed record ActivoDto(Guid Id, string Nombre, string Url, PersonaDto Propietario,
    DateTimeOffset CreadoEn, UltimoEscaneoDto? UltimoEscaneo);

public sealed record SolicitanteDto(Guid Id, string Nombre, string Rol);

public sealed record EscaneoSolicitadoDto(Guid Id, Guid ActivoId, string Estado, DateTimeOffset SolicitadoEn,
    SolicitanteDto SolicitadoPor, string Perfil);

public sealed record PerfilEscaneoDto(string Perfil, bool Disponible, int TiempoMaximoMinutos);

public sealed record ActivoResumenDto(Guid Id, string Nombre, string Url, PersonaDto Propietario);

public sealed record ConteoSeveridadDto(int Alta, int Media, int Baja, int Informativa)
{
    public static readonly ConteoSeveridadDto Cero = new(0, 0, 0, 0);
}

public sealed record AlertaMinDto(Guid Id, string EstadoEnvio);

public sealed record EscaneoDto(Guid Id, ActivoResumenDto Activo, string Estado, DateTimeOffset SolicitadoEn,
    DateTimeOffset? IniciadoEn, DateTimeOffset? FinalizadoEn, string? MotivoFallo, int TotalHallazgos,
    ConteoSeveridadDto ConteoPorSeveridad, SolicitanteDto SolicitadoPor, AlertaMinDto? Alerta, string Perfil,
    ProgresoEscaneoDto Progreso);

/// <summary>Estado de una fase: pendiente | en_curso | completada | omitida | fallida.</summary>
public sealed record FaseProgresoDto(string Clave, string Etiqueta, string Estado);

/// <summary>
/// Progreso por fases (GET /api/escaneos y /api/escaneos/{id}; también la carga del evento ProgresoEscaneo).
/// <c>Fase</c> es null si el escaneo no ha empezado o ya terminó; <c>FaseFallo</c> indica dónde falló.
/// </summary>
public sealed record ProgresoEscaneoDto(string? Fase, string? FaseEtiqueta, int? ProgresoFase, int ProgresoGlobal,
    int? UrlsDescubiertas, DateTimeOffset? FaseIniciadaEn, string? FaseFallo, string? FaseFalloEtiqueta,
    IReadOnlyList<FaseProgresoDto> Fases);

public sealed record IaDto(string Estado, string? Prioridad, decimal? ProbabilidadFalsoPositivo,
    bool? EsPosibleFalsoPositivo, string? Justificacion, string? VersionModelo);

public sealed record HallazgoDto(Guid Id, string Nombre, string Descripcion, string Severidad,
    string CategoriaOwasp, string OrigenCategoria, string UrlAfectada, string Recomendacion,
    string? MetodoHttp, string? Parametro, string? Evidencia, int? CweId, int Ocurrencias, IaDto Ia);

public sealed record ActivoMinDto(Guid Id, string Nombre);

public sealed record AlertaDto(Guid Id, Guid EscaneoId, ActivoMinDto Activo, DateTimeOffset CreadaEn,
    int TotalAltas, int TotalPosiblesFp, string Resumen, string EstadoEnvio, PersonaDto Destinatario);

public sealed record DashboardDto(int TotalActivos, IReadOnlyList<EscaneoDto> EscaneosRecientes,
    ConteoSeveridadDto HallazgosPorSeveridad, IReadOnlyList<AlertaDto> AlertasRecientes);

/// <summary>Página de resultados: <c>Total</c> es el número de elementos que cumplen el filtro.</summary>
public sealed record PaginaDto<T>(IReadOnlyList<T> Elementos, int Pagina, int Tamano, int Total);

public sealed record UsuarioAuditoriaDto(Guid Id, string Nombre, string Correo);

public sealed record RegistroAuditoriaDto(Guid Id, DateTimeOffset Fecha, UsuarioAuditoriaDto? Usuario,
    string? CorreoIntentado, string Accion, string? Recurso, string Resultado, string? IpOrigen);

public sealed record CategoriaMetricaDto(string Codigo, string Nombre, int Total);

public sealed record PuntoEvolucionDto(Guid EscaneoId, DateTimeOffset Fecha, string Activo, int Alta, int Media,
    int Baja, int Informativa);

public sealed record DuracionPerfilDto(string Perfil, int Escaneos, double? PromedioSegundos);

public sealed record PrioridadIAMetricaDto(int Alta, int Media, int Baja, int Pendiente);

public sealed record TotalesMetricasDto(int Activos, int Escaneos, int EscaneosTerminados, int EscaneosFallidos,
    int Hallazgos, int HallazgosAnalizados, int PosiblesFalsosPositivos, double PorcentajePosiblesFp);

public sealed record MetricasDto(DateTimeOffset? Desde, DateTimeOffset? Hasta, ConteoSeveridadDto PorSeveridad,
    IReadOnlyList<CategoriaMetricaDto> PorCategoria, IReadOnlyList<PuntoEvolucionDto> Evolucion,
    IReadOnlyList<DuracionPerfilDto> DuracionPorPerfil, PrioridadIAMetricaDto PrioridadIA, TotalesMetricasDto Totales);

public sealed record UsuarioAdminDto(Guid Id, string Nombre, string Correo, string Rol, bool Activo,
    bool RecibirAlertasCorreo, DateTimeOffset CreadoEn, DateTimeOffset? BloqueadoHasta);

public sealed record PerfilUsuarioDto(Guid Id, string Nombre, string Correo, string Rol, bool RecibirAlertasCorreo);

public sealed record PerfilEscaneoConfigDto(string Perfil, bool Disponible, int TiempoMaximoMinutos, string Politica,
    string ReglasActivas, string ReglasExcluidas, string IntensidadAtaque, bool SpiderAjax, bool EscaneoActivo,
    int SegundosSpider, int SegundosSpiderAjax, int SegundosEscaneoActivo, int SegundosPasivo);

/// <summary>Objetivo permitido SIN secretos: nunca expone usuario, contraseña, cuerpo de login ni tokens.</summary>
public sealed record ObjetivoConfigDto(string Nombre, string Url, int UrlsSemilla, bool UsarSpiderAjax,
    bool Autenticado, string? TipoAutenticacion);

public sealed record ConfiguracionEscaneoDto(bool CompletoHabilitado, IReadOnlyList<PerfilEscaneoConfigDto> Perfiles,
    IReadOnlyList<ObjetivoConfigDto> Objetivos);
