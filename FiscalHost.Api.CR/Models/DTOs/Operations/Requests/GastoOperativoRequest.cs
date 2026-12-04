using System.Text.Json.Serialization;
using System;
using System.ComponentModel.DataAnnotations;
using FiscalHost.Api.CR.Models.Enums;

namespace FiscalHost.Api.CR.Models.DTOs.Operations.Requests;

// ========================================================================
// DTO de Request (Entrada): Contiene, únicamente, los datos que el usuario
// o frontend envía a la API al realizar una petición, sin incluir
// identificadores generados ni campos de auditoría internos.
// ========================================================================


public class GastoOperativoRequest
{
    public Guid? PropiedadId { get; set; }

    [Required]
    [MaxLength(200)]
    public string Proveedor { get; set; } = string.Empty;

    [MaxLength(100)]
    public string? NumeroFactura { get; set; }

    [MaxLength(50)]
    public string? ClaveNumericaHacienda { get; set; }

    [Required]
    public DateOnly FechaEmision { get; set; }

    public string? Descripcion { get; set; }

    [Required]
    public decimal MontoTotal { get; set; }

    /// <summary>
    /// IVA soportado (13%). Si no se proporciona, se calcula automáticamente: MontoTotal - (MontoTotal / 1.13).
    /// </summary>
    public decimal? MontoIvaSoportado { get; set; }

    /// <summary>
    /// Monto neto (sin IVA). Si no se proporciona, se calcula automáticamente: MontoTotal / 1.13.
    /// </summary>
    public decimal? MontoNeto { get; set; }

    [Required]
    public TipoMoneda Moneda { get; set; }

    /// <summary>
    /// Tipo de cambio aplicado para convertir a colones. Si no se envía, se asume 1.
    /// </summary>
    public decimal? TipoCambio { get; set; }

    [Required]
    [MaxLength(50)]
    public string TipoGasto { get; set; } = string.Empty;

    [Required]
    public bool EsDeducibleRenta { get; set; }

    [Required]
    public bool EsCreditoFiscalValido { get; set; }

    [MaxLength(500)]
    public string? EvidenciaUrl { get; set; }

    [MaxLength(255)]
    public string? EvidenciaNombreArchivo { get; set; }

    [MaxLength(50)]
    public string? EvidenciaTipoMime { get; set; }

    public long? EvidenciaTamanioBytes { get; set; }
}


