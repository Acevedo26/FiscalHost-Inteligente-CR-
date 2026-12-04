using System.Text.Json.Serialization;
using System;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;

namespace FiscalHost.Api.CR.Models.DTOs.Operations.Requests;

// ========================================================================
// DTO para la subida de comprobantes con OCR.
// ========================================================================
public class UploadComprobanteRequest
{
    public Guid? PropiedadId { get; set; }

    // Si viene, el comprobante se adjunta a un gasto ya existente en lugar de
    // crear uno nuevo (gasto registrado manualmente sin comprobante).
    public Guid? GastoId { get; set; }

    // El archivo adjunto (PDF o Imagen).
    [Required]
    public IFormFile Comprobante { get; set; } = null!;
}
