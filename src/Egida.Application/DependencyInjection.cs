using Egida.Application.Activos;
using Egida.Application.Alertas;
using Egida.Application.Auditoria;
using Egida.Application.AnalisisIA;
using Egida.Application.Autenticacion;
using Egida.Application.Configuracion;
using Egida.Application.Dashboard;
using Egida.Application.Escaneos;
using Egida.Application.Metricas;
using Egida.Application.Reportes;
using Egida.Application.Usuarios;
using Microsoft.Extensions.DependencyInjection;

namespace Egida.Application;

public static class DependencyInjection
{
    /// <summary>Casos de uso que atiende la API (respuesta inmediata, principio VI).</summary>
    public static IServiceCollection AgregarAplicacion(this IServiceCollection servicios)
    {
        servicios.AddScoped<ServicioAutenticacion>();
        servicios.AddScoped<ServicioActivos>();
        servicios.AddScoped<ServicioEscaneos>();
        servicios.AddScoped<ServicioAlertas>();
        servicios.AddScoped<ServicioDashboard>();
        servicios.AddScoped<ServicioAuditoria>();
        servicios.AddScoped<ServicioMetricas>();
        servicios.AddScoped<ServicioReportes>();
        servicios.AddScoped<ServicioUsuarios>();
        servicios.AddScoped<ServicioPerfil>();
        servicios.AddScoped<ServicioConfiguracion>();
        return servicios;
    }

    /// <summary>Casos de uso diferidos que corren en el Worker: escaneo, IA y correo.</summary>
    public static IServiceCollection AgregarCasosUsoWorker(this IServiceCollection servicios)
    {
        servicios.AddScoped<EjecutorEscaneos>();
        servicios.AddScoped<ServicioAnalisisIA>();
        servicios.AddScoped<GeneradorAlertas>();
        servicios.AddScoped<ServicioEnvioAlertas>();
        return servicios;
    }
}
