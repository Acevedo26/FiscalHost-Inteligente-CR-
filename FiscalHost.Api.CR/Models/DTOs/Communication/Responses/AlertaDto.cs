using System.Text.Json.Serialization;
using System;
using FiscalHost.Api.CR.Models.Enums;

namespace FiscalHost.Api.CR.Models.DTOs.Communication.Responses;

// ========================================================================
// DTO de Response (Salida): Contiene la información formateada que la API
// le devuelve al frontend para mostrar en pantalla, ocultando, de esta
// manera, cualquier dato sensible.
// ========================================================================


public class AlertaDto
{
    public Guid AlertaId { get; set; }
    [JsonIgnore]
    public Guid UsuarioId { get; set; }
    public Guid? ObligacionId { get; set; }
    public TipoAlerta TipoAlerta { get; set; }
    public string Titulo { get; set; } = string.Empty;
    public string Mensaje { get; set; } = string.Empty;
    /// <summary>Prioridad numérica original (1 = más urgente … 5 = menos urgente).</summary>
    public short Prioridad { get; set; }
    /// <summary>Nivel de prioridad para mostrar: ALTA, MEDIA o BAJA.</summary>
    public string PrioridadNivel { get; set; } = string.Empty;
    /// <summary>Fecha de vencimiento de la obligación asociada, si existe.</summary>
    public DateOnly? FechaVencimiento { get; set; }
    public decimal? MontoEstimado { get; set; }
    public CanalNotificacion Canal { get; set; }
    public EstadoNotificacion Estado { get; set; }
    public string AccionSugerida { get; set; } = string.Empty;
    public DateTimeOffset FechaProgramada { get; set; }
    public DateTimeOffset? FechaEnvio { get; set; }
    public DateTimeOffset? FechaLectura { get; set; }
    public short IntentosEnvio { get; set; }
}


