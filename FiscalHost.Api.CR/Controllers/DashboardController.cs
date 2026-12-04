using FiscalHost.Api.CR.Extensions;
using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using FiscalHost.Api.CR.Services;
using FiscalHost.Api.CR.Models.DTOs.Dashboard;
using Microsoft.AspNetCore.Authorization;

namespace FiscalHost.Api.CR.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class DashboardController : ControllerBase
{
    private readonly IDashboardService _dashboardService;

    public DashboardController(IDashboardService dashboardService)
    {
        _dashboardService = dashboardService;
    }

    /// <summary>
    /// Devuelve las métricas del dashboard. Acepta un rango explícito
    /// (fechaInicio/fechaFin) o un período (anio/mes). Si no se envía nada,
    /// usa el mes actual.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<DashboardResponseDto>> GetDashboardData(
        [FromQuery] DateTime? fechaInicio,
        [FromQuery] DateTime? fechaFin,
        [FromQuery] int? anio,
        [FromQuery] int? mes)
    {
        var usuarioId = User.GetUsuarioId();

        DateTime inicio;
        DateTime fin;

        if (anio.HasValue || mes.HasValue)
        {
            if (!anio.HasValue || !mes.HasValue)
            {
                return BadRequest("Debe enviar 'anio' y 'mes' juntos.");
            }

            if (mes.Value < 1 || mes.Value > 12)
            {
                return BadRequest("El mes debe estar entre 1 y 12.");
            }

            inicio = new DateTime(anio.Value, mes.Value, 1);
            fin = inicio.AddMonths(1).AddTicks(-1);
        }
        else
        {
            var ahora = DateTime.UtcNow;
            inicio = fechaInicio ?? new DateTime(ahora.Year, ahora.Month, 1);
            fin = fechaFin ?? inicio.AddMonths(1).AddTicks(-1);
        }

        if (inicio > fin)
        {
            return BadRequest("La fecha de inicio no puede ser posterior a la fecha de fin.");
        }

        var result = await _dashboardService.GetDashboardDataAsync(usuarioId, inicio, fin);
        return Ok(result);
    }
}
