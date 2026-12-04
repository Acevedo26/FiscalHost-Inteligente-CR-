using System;
using System.Text.Json;
using System.Threading.Tasks;
using FiscalHost.Api.CR.Exceptions;
using FiscalHost.Api.CR.Models.DTOs.Operations.Requests;
using FiscalHost.Api.CR.Models.Entities.Audit;
using FiscalHost.Api.CR.Models.Entities.Operations;
using FiscalHost.Api.CR.Models.Enums.Audit;
using FiscalHost.Api.CR.Models.Enums.Operations;
using FiscalHost.Api.CR.Repositories;
using Microsoft.EntityFrameworkCore;

namespace FiscalHost.Api.CR.Services;

public interface IOperacionManualService
{
    Task<(bool success, string? error)> RegistrarReservaAsync(string anfitrionId, CreateReservaRequest request);

    Task<(bool success, string? error)> RegistrarGastoAsync(Guid usuarioId, GastoOperativoRequest request);

    // Nuevos métodos de la HU-007
    Task<(bool success, string? error)> SubirComprobanteGastoAsync(Guid usuarioId, UploadComprobanteRequest request);
    Task<(bool success, string? error)> ActualizarGastoAsync(Guid id, UpdateGastoRequest request);
    Task<(bool success, string? error)> EliminarGastoAsync(Guid id, DeleteGastoRequest request);
    Task<(bool success, string? error)> ActualizarReservaAsync(string id, UpdateReservaRequest request);
    Task<(bool success, string? error)> EliminarReservaAsync(string id, DeleteReservaRequest request);
    Task<IEnumerable<FiscalHost.Api.CR.Models.DTOs.Operations.Responses.GastoDto>> GetGastosAsync(Guid usuarioId);
    Task<IEnumerable<FiscalHost.Api.CR.Models.DTOs.Operations.Responses.ReservaDto>> GetReservasAsync(Guid usuarioId);
}

public class OperacionManualService(
    IOperacionManualRepository repository,
    IBlobStorageService blobStorageService,
    IOcrService ocrService)
    : IOperacionManualService
{
    public async Task<(bool success, string? error)> RegistrarReservaAsync(string anfitrionId, CreateReservaRequest request)
    {
        if (request.MontoBruto <= 0) return (false, "El monto debe ser mayor que cero.");
        if (request.FechaInicio > DateTime.UtcNow) return (false, "La fecha de reserva no puede ser futura.");

        if (!Guid.TryParse(anfitrionId, out var usuarioId))
        {
            return (false, "El identificador del usuario no es válido.");
        }

        // Columnas `timestamp with time zone`: Npgsql exige DateTime con Kind=Utc.
        var fechaInicio = NormalizarUtc(request.FechaInicio);
        var fechaFin = request.FechaFin == default ? fechaInicio : NormalizarUtc(request.FechaFin);
        if (fechaFin < fechaInicio) fechaFin = fechaInicio;

        // Calculate monto in colones
        var montoColones = request.MontoBruto * request.TipoCambio;

        var (montoGravado, montoExento, montoIva, retencion) =
            CalcularMontosReserva(montoColones, request.ClasificacionFiscal);

        // Se respeta el período enviado; si viene vacío se deriva de la fecha.
        var periodoAnio = request.PeriodoFiscalAnio > 0
            ? request.PeriodoFiscalAnio
            : (short)fechaInicio.Year;
        var periodoMes = request.PeriodoFiscalMes > 0
            ? request.PeriodoFiscalMes
            : (short)fechaInicio.Month;

        // Se escribe en la tabla canónica `reserva`: es la única que consultan
        // dashboard, cálculo de IVA/renta, borrador y listado de ingresos.
        var reserva = new Reserva
        {
            ReservaId = Guid.NewGuid(),
            UsuarioId = usuarioId,
            PropiedadId = request.PropiedadId,
            FechaInicio = fechaInicio,
            FechaFin = fechaFin,
            NombreHuesped = string.IsNullOrWhiteSpace(request.NombreHuesped)
                ? "Huésped General"
                : request.NombreHuesped,
            IdentificacionHuesped = request.IdentificacionHuesped,
            PaisOrigenHuesped = request.PaisOrigenHuesped,
            MontoBruto = request.MontoBruto,
            Moneda = request.Moneda,
            TipoCambio = request.TipoCambio,
            MontoColones = montoColones,
            ClasificacionFiscal = request.ClasificacionFiscal,
            MontoGravado = montoGravado,
            MontoExento = montoExento,
            MontoIvaCalculado = montoIva,
            RetencionExtranjera = retencion,
            PlataformaOrigen = request.PlataformaOrigen,
            FuenteRegistro = FuenteRegistro.MANUAL,
            ReferenciaPlataforma = request.ReferenciaPlataforma,
            FueReclasificada = false,
            PeriodoFiscalAnio = periodoAnio,
            PeriodoFiscalMes = periodoMes,
            // "CONFIRMADA": un ingreso cargado manualmente ya está validado por el
            // usuario; no debe bloquear el cálculo de IVA como "EN_REVISION".
            Estado = "CONFIRMADA",
            Metadata = string.IsNullOrWhiteSpace(request.Metadata) ? "{}" : request.Metadata
        };

        await repository.AddReservaCanonicaAsync(reserva);
        await repository.SaveChangesAsync();
        return (true, null);
    }

    private static DateTime NormalizarUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc
            ? value
            : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    // Misma convención que ImportacionMasivaService: el monto en colones es la
    // base gravable y el IVA se calcula como 13% sobre esa base.
    private static (decimal montoGravado, decimal montoExento, decimal montoIva, decimal retencion)
        CalcularMontosReserva(decimal montoColones, ClasificacionFiscal clasificacion)
    {
        switch (clasificacion)
        {
            case ClasificacionFiscal.EXENTO:
                return (0m, montoColones, 0m, 0m);

            case ClasificacionFiscal.GRAVADO_CON_RETENCION:
                return (
                    montoColones,
                    0m,
                    Math.Round(montoColones * 0.13m, 2, MidpointRounding.AwayFromZero),
                    Math.Round(montoColones * 0.15m, 2, MidpointRounding.AwayFromZero));

            default: // GRAVADO
                return (
                    montoColones,
                    0m,
                    Math.Round(montoColones * 0.13m, 2, MidpointRounding.AwayFromZero),
                    0m);
        }
    }

    public async Task<(bool success, string? error)> RegistrarGastoAsync(Guid usuarioId, GastoOperativoRequest request)
    {
        if (request.MontoTotal <= 0) return (false, "El monto debe ser mayor que cero.");
        if (request.FechaEmision > DateOnly.FromDateTime(DateTime.UtcNow)) return (false, "La fecha del gasto no puede ser futura.");

        // Calcular IVA y monto neto si no vienen proporcionados (IVA 13% Costa Rica)
        decimal montoNeto = request.MontoNeto ?? Math.Round(request.MontoTotal / 1.13m, 2, MidpointRounding.AwayFromZero);
        decimal montoIvaSoportado = request.MontoIvaSoportado ?? (request.MontoTotal - montoNeto);
        decimal tipoCambio = request.TipoCambio ?? 1m;

        var gasto = new Gasto
        {
            GastoId = Guid.NewGuid(),
            UsuarioId = usuarioId,
            PropiedadId = request.PropiedadId,
            Proveedor = request.Proveedor,
            NumeroFactura = request.NumeroFactura,
            ClaveNumericaHacienda = request.ClaveNumericaHacienda,
            Descripcion = request.Descripcion,
            MontoTotal = request.MontoTotal,
            MontoIvaSoportado = montoIvaSoportado,
            MontoNeto = montoNeto,
            Moneda = request.Moneda,
            TipoCambio = tipoCambio,
            // Campo derivado que suman dashboard y reportes.
            MontoColones = request.MontoTotal * tipoCambio,
            TipoGasto = request.TipoGasto,
            EsDeducibleRenta = request.EsDeducibleRenta,
            EsCreditoFiscalValido = request.EsCreditoFiscalValido,
            EvidenciaUrl = request.EvidenciaUrl,
            EvidenciaNombreArchivo = request.EvidenciaNombreArchivo,
            EvidenciaTipoMime = request.EvidenciaTipoMime,
            EvidenciaTamanioBytes = request.EvidenciaTamanioBytes,
            FechaEmision = request.FechaEmision,
            // El gasto ya viene con sus datos completos: se marca VALIDO para no
            // bloquear el cálculo de IVA con el estado PENDIENTE.
            EstadoValidacion = EstadoValidacion.VALIDO,
            FuenteRegistro = FuenteRegistro.MANUAL,
            PeriodoFiscalAnio = (short)request.FechaEmision.Year,
            PeriodoFiscalMes = (short)request.FechaEmision.Month
        };

        await repository.AddGastoAsync(gasto);
        await repository.SaveChangesAsync();
        return (true, null);
    }

    // ========================================================================
    // Implementación de HU-007: Subir Comprobante (Azure Blob + OCR)
    // ========================================================================
    public async Task<(bool success, string? error)> SubirComprobanteGastoAsync(Guid usuarioId, UploadComprobanteRequest request)
    {
        if (request.Comprobante == null || request.Comprobante.Length == 0)
        {
            return (false, "El archivo proporcionado está vacío o no es válido.");
        }

        try
        {
            // 1. Copiar a MemoryStream para poder reutilizarlo en OCR
            using var ms = new MemoryStream();
            await request.Comprobante.CopyToAsync(ms);

            // 2. Almacenamiento local en disco
            ms.Position = 0;
            string fileUrl = await blobStorageService.UploadAsync(
                ms,
                request.Comprobante.FileName,
                request.Comprobante.ContentType);

            // 3. Extracción de Metadatos mediante OCR
            ms.Position = 0;
            var ocrResult = await ocrService.ExtractMetadataAsync(ms, request.Comprobante.ContentType);

            // 3. Validación de Duplicados
            //    Al adjuntar a un gasto existente no se valida duplicado: el mismo
            //    gasto ya tiene esa factura registrada.
            if (!request.GastoId.HasValue &&
                ocrResult.Exitoso && !string.IsNullOrEmpty(ocrResult.Proveedor) && !string.IsNullOrEmpty(ocrResult.NumeroFactura))
            {
                bool esDuplicado = await repository.ExisteGastoDuplicadoAsync(ocrResult.Proveedor, ocrResult.NumeroFactura);
                if (esDuplicado)
                {
                    return (false, $"El sistema bloqueó el registro: Ya existe la factura {ocrResult.NumeroFactura} para el proveedor {ocrResult.Proveedor}.");
                }
            }

            // 4. Lógica de Crédito Fiscal y Régimen de Utilidades
            // Un gasto es "Crédito Fiscal Válido" automáticamente si el OCR fue exitoso y encontró datos mínimos.
            bool esCreditoValido = ocrResult.Exitoso;

            if (!ocrResult.Exitoso || !ocrResult.MontoTotal.HasValue)
            {
                throw new FiscalHost.Api.CR.Exceptions.BusinessRuleValidationException(
                    "El OCR no pudo extraer los datos del comprobante. Complete los campos manualmente.",
                    new
                    {
                        exitoOcr = false,
                        evidenciaUrl = fileUrl,
                        datosExtraidos = ocrResult
                    }
                );
            }

            var fechaEmision = ocrResult.FechaEmision ?? DateOnly.FromDateTime(DateTime.UtcNow);

            // 5. Adjuntar el comprobante a un gasto existente.
            if (request.GastoId.HasValue)
            {
                var existente = await repository.GetGastoByIdAsync(request.GastoId.Value);
                // Control de acceso: el gasto debe pertenecer al usuario autenticado.
                if (existente == null || existente.UsuarioId != usuarioId)
                {
                    return (false, "Gasto no encontrado.");
                }

                string valorAnterior = JsonSerializer.Serialize(new
                {
                    existente.EvidenciaUrl,
                    existente.EsCreditoFiscalValido,
                    existente.EstadoValidacion
                });

                existente.EvidenciaUrl = fileUrl;
                existente.EvidenciaNombreArchivo = request.Comprobante.FileName;
                existente.EvidenciaTipoMime = request.Comprobante.ContentType;
                existente.EvidenciaTamanioBytes = request.Comprobante.Length;
                existente.EstadoOcr = ocrResult.Exitoso ? EstadoOcr.PROCESADO : EstadoOcr.ILEGIBLE;
                existente.DatosExtraidosOcr = JsonSerializer.Serialize(ocrResult);
                existente.EsCreditoFiscalValido = esCreditoValido;
                existente.EsDeducibleRenta = existente.EsDeducibleRenta || esCreditoValido;
                existente.EstadoValidacion = EstadoValidacion.VALIDO;
                existente.UpdatedAt = DateTimeOffset.UtcNow;

                // Completar datos faltantes con lo extraído por el OCR.
                if (ocrResult.MontoTotal.HasValue && existente.MontoTotal <= 0)
                {
                    existente.MontoTotal = ocrResult.MontoTotal.Value;
                    existente.MontoColones = ocrResult.MontoTotal.Value * (existente.TipoCambio ?? 1m);
                }
                if (!string.IsNullOrWhiteSpace(ocrResult.Proveedor) &&
                    (string.IsNullOrWhiteSpace(existente.Proveedor) || existente.Proveedor == "PENDIENTE"))
                {
                    existente.Proveedor = ocrResult.Proveedor;
                }
                if (!string.IsNullOrWhiteSpace(ocrResult.NumeroFactura) &&
                    string.IsNullOrWhiteSpace(existente.NumeroFactura))
                {
                    existente.NumeroFactura = ocrResult.NumeroFactura;
                }

                await repository.UpdateGastoAsync(existente);

                await repository.AddAuditoriaAsync(new AuditoriaOperacion
                {
                    UsuarioId = usuarioId,
                    Operacion = OperacionAuditoria.UPDATE,
                    TablaAfectada = "gasto",
                    RegistroId = existente.GastoId,
                    OldValues = valorAnterior,
                    NewValues = JsonSerializer.Serialize(new
                    {
                        existente.EvidenciaUrl,
                        existente.EsCreditoFiscalValido,
                        existente.EstadoValidacion
                    }),
                    CamposModificados = ["evidencia_url", "es_credito_fiscal_valido", "estado_validacion"],
                    Justificacion = "Adjuntar comprobante de gasto"
                });

                await repository.SaveChangesAsync();
                return (true, null);
            }

            var gasto = new Gasto
            {
                GastoId = Guid.NewGuid(),
                UsuarioId = usuarioId,
                PropiedadId = request.PropiedadId,
                Proveedor = ocrResult.Proveedor ?? "PENDIENTE",
                NumeroFactura = ocrResult.NumeroFactura ?? "PENDIENTE",
                FechaEmision = fechaEmision,
                MontoTotal = ocrResult.MontoTotal!.Value,
                EvidenciaUrl = fileUrl,
                EvidenciaNombreArchivo = request.Comprobante.FileName,
                EvidenciaTipoMime = request.Comprobante.ContentType,
                EvidenciaTamanioBytes = request.Comprobante.Length,
                EstadoOcr = ocrResult.Exitoso ? EstadoOcr.PROCESADO : EstadoOcr.ILEGIBLE,
                DatosExtraidosOcr = JsonSerializer.Serialize(ocrResult),
                EsCreditoFiscalValido = esCreditoValido,
                EsDeducibleRenta = esCreditoValido, // Se marca como deducible automáticamente si es válido.
                FuenteRegistro = FuenteRegistro.MANUAL,
                Moneda = TipoMoneda.CRC, // Por defecto Colones,
                TipoCambio = 1m,
                // Campo derivado que suman dashboard y reportes.
                MontoColones = ocrResult.MontoTotal!.Value,
                TipoGasto = "General",
                // El OCR ya extrajo los datos: el gasto queda validado y no bloquea el cálculo de IVA.
                EstadoValidacion = EstadoValidacion.VALIDO,
                PeriodoFiscalAnio = (short)fechaEmision.Year,
                PeriodoFiscalMes = (short)fechaEmision.Month
            };

            await repository.AddGastoAsync(gasto);

            // Registrar Auditoría Inicial
            await repository.AddAuditoriaAsync(new AuditoriaOperacion
            {
                UsuarioId = usuarioId,
                Operacion = OperacionAuditoria.INSERT,
                TablaAfectada = "gasto",
                NewValues = JsonSerializer.Serialize(new { gasto.Proveedor, gasto.NumeroFactura, gasto.EstadoOcr })
            });

            await repository.SaveChangesAsync();
            return (true, null);
        }
        catch (BusinessRuleValidationException)
        {
            // No atrapar: dejar que suba al middleware para devolver 422 con detalles (evidenciaUrl, datosExtraidos)
            throw;
        }
        catch (Exception ex)
        {
            return (false, $"Ocurrió un error interno al procesar el archivo: {ex.Message}");
        }
    }

    // ========================================================================
    // Implementación de HU-007: Modificación con Auditoría Estricta (Ley 8968)
    // ========================================================================
    public async Task<(bool success, string? error)> ActualizarGastoAsync(Guid id, UpdateGastoRequest request)
    {
        // 1. Validación Estricta de la Justificación
        if (string.IsNullOrWhiteSpace(request.Justificacion))
        {
            return (false, "Error: La Ley 8968 exige proporcionar una Justificación válida para modificar un comprobante.");
        }

        var gasto = await repository.GetGastoByIdAsync(id);
        if (gasto == null) return (false, "Gasto no encontrado.");

        // Guardamos el estado anterior para la bitácora
        string valorAnterior = JsonSerializer.Serialize(new 
        { 
            gasto.MontoTotal, gasto.Proveedor, gasto.NumeroFactura, gasto.EsCreditoFiscalValido
        });

        // Calcular IVA y monto neto si no vienen proporcionados (IVA 13% Costa Rica)
        decimal montoNeto = request.MontoNeto ?? Math.Round(request.MontoTotal / 1.13m, 2, MidpointRounding.AwayFromZero);
        decimal montoIvaSoportado = request.MontoIvaSoportado ?? (request.MontoTotal - montoNeto);

        // Aplicamos los cambios
        gasto.Proveedor = request.Proveedor;
        gasto.NumeroFactura = request.NumeroFactura;
        gasto.FechaEmision = request.FechaEmision;
        gasto.MontoTotal = request.MontoTotal;
        gasto.MontoIvaSoportado = montoIvaSoportado;
        gasto.MontoNeto = montoNeto;
        gasto.Moneda = request.Moneda;
        gasto.TipoCambio = request.TipoCambio ?? gasto.TipoCambio ?? 1m;
        // Recalcular campos derivados: monto en colones y período fiscal.
        gasto.MontoColones = request.MontoTotal * gasto.TipoCambio.Value;
        gasto.PeriodoFiscalAnio = (short)request.FechaEmision.Year;
        gasto.PeriodoFiscalMes = (short)request.FechaEmision.Month;
        gasto.TipoGasto = request.TipoGasto;
        gasto.EsDeducibleRenta = request.EsDeducibleRenta;
        gasto.Descripcion = request.Descripcion;
        gasto.UpdatedAt = DateTimeOffset.UtcNow;

        string valorNuevo = JsonSerializer.Serialize(new 
        { 
            gasto.MontoTotal, gasto.Proveedor, gasto.NumeroFactura, gasto.EsCreditoFiscalValido
        });

        await repository.UpdateGastoAsync(gasto);

        await repository.AddAuditoriaAsync(new AuditoriaOperacion
        {
            UsuarioId = gasto.UsuarioId,
            Operacion = OperacionAuditoria.UPDATE,
            TablaAfectada = "gasto",
            RegistroId = gasto.GastoId,
            OldValues = valorAnterior,
            NewValues = valorNuevo,
            CamposModificados = ["proveedor", "numero_factura", "fecha_emision", "monto_total", "monto_iva_soportado", "monto_neto", "moneda", "tipo_gasto", "es_deducible_renta", "descripcion"],
            Justificacion = request.Justificacion
        });

        await repository.SaveChangesAsync();
        return (true, null);
    }

    // ========================================================================
    // Implementación de HU-007: Eliminación con Auditoría Estricta (Ley 8968)
    // ========================================================================
    public async Task<(bool success, string? error)> EliminarGastoAsync(Guid id, DeleteGastoRequest request)
    {
        // 1. Validación Estricta de la Justificación
        if (string.IsNullOrWhiteSpace(request.Justificacion))
        {
            return (false, "Error: La Ley 8968 exige proporcionar una Justificación válida para eliminar un comprobante.");
        }

        var gasto = await repository.GetGastoByIdAsync(id);
        if (gasto == null) return (false, "Gasto no encontrado.");

        string valorAnterior = JsonSerializer.Serialize(new 
        { 
            gasto.MontoTotal, gasto.Proveedor, gasto.NumeroFactura
        });

        await repository.DeleteGastoAsync(gasto);

        await repository.AddAuditoriaAsync(new AuditoriaOperacion
        {
            UsuarioId = gasto.UsuarioId,
            Operacion = OperacionAuditoria.DELETE,
            TablaAfectada = "gasto",
            RegistroId = gasto.GastoId,
            OldValues = valorAnterior,
            Justificacion = request.Justificacion
        });

        await repository.SaveChangesAsync();
        return (true, null);
    }

    public async Task<(bool success, string? error)> ActualizarReservaAsync(string id, UpdateReservaRequest request)
    {
        string razon = request.ObtenerRazon();
        if (string.IsNullOrWhiteSpace(razon))
        {
            return (false, "Error: La Ley 8968 exige proporcionar una Razón de cambio o Justificación válida para modificar una reserva.");
        }

        if (Guid.TryParse(id, out var guidId))
        {
            // Optimistic concurrency: retry up to 3 times on conflict
            for (int attempt = 0; attempt < 3; attempt++)
            {
                var reserva = await repository.GetReservaByIdAsync(guidId);
                if (reserva == null)
                    return (false, "Reserva no encontrada.");

                string valorAnterior = JsonSerializer.Serialize(new
                {
                    reserva.MontoColones,
                    reserva.MontoBruto,
                    reserva.NombreHuesped,
                    reserva.FechaInicio
                });

                reserva.MontoColones = request.Monto;
                reserva.MontoBruto = request.Monto;
                if (request.FechaReserva.HasValue)
                {
                    reserva.FechaInicio = request.FechaReserva.Value;
                }
                if (!string.IsNullOrWhiteSpace(request.Huesped))
                {
                    reserva.NombreHuesped = request.Huesped;
                }

                string valorNuevo = JsonSerializer.Serialize(new
                {
                    reserva.MontoColones,
                    reserva.MontoBruto,
                    reserva.NombreHuesped,
                    reserva.FechaInicio
                });

                await repository.UpdateReservaAsync(reserva);
                await repository.AddAuditoriaAsync(new AuditoriaOperacion
                {
                    UsuarioId = reserva.UsuarioId,
                    Operacion = OperacionAuditoria.UPDATE,
                    TablaAfectada = "reserva",
                    RegistroId = reserva.ReservaId,
                    OldValues = valorAnterior,
                    NewValues = valorNuevo,
                    CamposModificados = ["monto_colones", "monto_bruto", "nombre_huesped", "fecha_inicio"],
                    Justificacion = razon
                });

                try
                {
                    await repository.SaveChangesAsync();
                    return (true, null);
                }
                catch (DbUpdateConcurrencyException)
                {
                    if (attempt == 2)
                        return (false, "La reserva fue modificada por otro proceso. Intente nuevamente.");
                    // Re-read entity for next attempt
                    continue;
                }
            }
        }

        if (int.TryParse(id, out var intId))
        {
            var reservaDirecta = await repository.GetReservaDirectaByIdAsync(intId);
            if (reservaDirecta != null)
            {
                string valorAnterior = JsonSerializer.Serialize(new
                {
                    reservaDirecta.Monto,
                    reservaDirecta.Huesped,
                    reservaDirecta.FechaReserva
                });

                reservaDirecta.Monto = request.Monto;
                if (request.FechaReserva.HasValue)
                {
                    reservaDirecta.FechaReserva = request.FechaReserva.Value;
                }
                if (!string.IsNullOrWhiteSpace(request.Huesped))
                {
                    reservaDirecta.Huesped = request.Huesped;
                }

                string valorNuevo = JsonSerializer.Serialize(new
                {
                    reservaDirecta.Monto,
                    reservaDirecta.Huesped,
                    reservaDirecta.FechaReserva
                });

                await repository.UpdateReservaDirectaAsync(reservaDirecta);
                Guid.TryParse(reservaDirecta.AnfitrionId, out var usuarioId);

                await repository.AddAuditoriaAsync(new AuditoriaOperacion
                {
                    UsuarioId = usuarioId,
                    Operacion = OperacionAuditoria.UPDATE,
                    TablaAfectada = "reserva_directa",
                    RegistroId = Guid.Empty,
                    OldValues = valorAnterior,
                    NewValues = valorNuevo,
                    CamposModificados = ["monto", "huesped", "fecha_reserva"],
                    Justificacion = razon
                });

                await repository.SaveChangesAsync();
                return (true, null);
            }
        }

        return (false, "Reserva no encontrada.");
    }

    public async Task<(bool success, string? error)> EliminarReservaAsync(string id, DeleteReservaRequest request)
    {
        string razon = request.ObtenerRazon();
        if (string.IsNullOrWhiteSpace(razon))
        {
            return (false, "Error: La Ley 8968 exige proporcionar una Razón de cambio o Justificación válida para eliminar una reserva.");
        }

        if (Guid.TryParse(id, out var guidId))
        {
            var reserva = await repository.GetReservaByIdAsync(guidId);
            if (reserva != null)
            {
                string valorAnterior = JsonSerializer.Serialize(new
                {
                    reserva.MontoColones,
                    reserva.NombreHuesped,
                    reserva.FechaInicio
                });

                await repository.DeleteReservaAsync(reserva);
                await repository.AddAuditoriaAsync(new AuditoriaOperacion
                {
                    UsuarioId = reserva.UsuarioId,
                    Operacion = OperacionAuditoria.DELETE,
                    TablaAfectada = "reserva",
                    RegistroId = reserva.ReservaId,
                    OldValues = valorAnterior,
                    Justificacion = razon
                });

                await repository.SaveChangesAsync();
                return (true, null);
            }
        }

        if (int.TryParse(id, out var intId))
        {
            var reservaDirecta = await repository.GetReservaDirectaByIdAsync(intId);
            if (reservaDirecta != null)
            {
                string valorAnterior = JsonSerializer.Serialize(new
                {
                    reservaDirecta.Monto,
                    reservaDirecta.Huesped,
                    reservaDirecta.FechaReserva
                });

                await repository.DeleteReservaDirectaAsync(reservaDirecta);
                Guid.TryParse(reservaDirecta.AnfitrionId, out var usuarioId);

                await repository.AddAuditoriaAsync(new AuditoriaOperacion
                {
                    UsuarioId = usuarioId,
                    Operacion = OperacionAuditoria.DELETE,
                    TablaAfectada = "reserva_directa",
                    RegistroId = Guid.Empty,
                    OldValues = valorAnterior,
                    Justificacion = razon
                });

                await repository.SaveChangesAsync();
                return (true, null);
            }
        }

        return (false, "Reserva no encontrada.");
    }

    public async Task<IEnumerable<FiscalHost.Api.CR.Models.DTOs.Operations.Responses.GastoDto>> GetGastosAsync(Guid usuarioId)
    {
        var gastos = await repository.GetGastosByUsuarioIdAsync(usuarioId);
        return gastos.Select(g => new FiscalHost.Api.CR.Models.DTOs.Operations.Responses.GastoDto
        {
            GastoId = g.GastoId,
            PropiedadId = g.PropiedadId,
            Proveedor = g.Proveedor,
            Descripcion = g.Descripcion,
            NumeroFactura = g.NumeroFactura,
            FechaEmision = g.FechaEmision,
            MontoTotal = g.MontoTotal,
            EsCreditoFiscalValido = g.EsCreditoFiscalValido,
            EstadoOcr = g.EstadoOcr,
            EstadoValidacion = g.EstadoValidacion
        });
    }

    public async Task<IEnumerable<FiscalHost.Api.CR.Models.DTOs.Operations.Responses.ReservaDto>> GetReservasAsync(Guid usuarioId)
    {
        var reservas = await repository.GetReservasByUsuarioIdAsync(usuarioId);
        return reservas.Select(r => new FiscalHost.Api.CR.Models.DTOs.Operations.Responses.ReservaDto
        {
            ReservaId = r.ReservaId,
            FechaInicio = r.FechaInicio,
            MontoColones = r.MontoColones,
            NombreHuesped = r.NombreHuesped,
            ClasificacionFiscal = r.ClasificacionFiscal,
            PlataformaOrigen = r.PlataformaOrigen
        });
    }
}
