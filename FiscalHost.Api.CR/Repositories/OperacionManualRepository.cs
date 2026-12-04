using Microsoft.EntityFrameworkCore;
using FiscalHost.Api.CR.Data;
using FiscalHost.Api.CR.Models.Entities.Audit;
using FiscalHost.Api.CR.Models.Entities.Operations;

namespace FiscalHost.Api.CR.Repositories;

public interface IOperacionManualRepository
{
    Task AddReservaAsync(ReservaDirecta reserva);

    Task AddReservaCanonicaAsync(Reserva reserva);

    Task AddGastoAsync(Gasto gasto);
    
    Task<Gasto?> GetGastoByIdAsync(Guid id);

    Task UpdateGastoAsync(Gasto gasto);

    Task DeleteGastoAsync(Gasto gasto);

    Task<bool> ExisteGastoDuplicadoAsync(string proveedor, string numeroFactura);
    Task<IEnumerable<Gasto>> GetGastosByUsuarioIdAsync(Guid usuarioId);
    Task<IEnumerable<Reserva>> GetReservasByUsuarioIdAsync(Guid usuarioId);
    Task<Reserva?> GetReservaByIdAsync(Guid id);
    Task<ReservaDirecta?> GetReservaDirectaByIdAsync(int id);
    Task UpdateReservaAsync(Reserva reserva);
    Task DeleteReservaAsync(Reserva reserva);
    Task UpdateReservaDirectaAsync(ReservaDirecta reserva);
    Task DeleteReservaDirectaAsync(ReservaDirecta reserva);

    Task AddAuditoriaAsync(AuditoriaOperacion auditoria);

    Task SaveChangesAsync();
}

public class OperacionManualRepository(AppDbContext context) : IOperacionManualRepository
{
    public async Task AddReservaAsync(ReservaDirecta reserva)
    {
        await context.ReservasDirectas.AddAsync(reserva);
    }

    // Persiste la reserva en la tabla canónica `reserva`, que es la que leen
    // dashboard, cálculos fiscales, borrador y el listado de ingresos.
    public async Task AddReservaCanonicaAsync(Reserva reserva)
    {
        await context.Reservas.AddAsync(reserva);
    }

    public async Task AddGastoAsync(Gasto gasto)
    {
        await context.Gastos.AddAsync(gasto);
    }

    public async Task<Gasto?> GetGastoByIdAsync(Guid id)
    {
        return await context.Gastos.FirstOrDefaultAsync(g => g.GastoId == id);
    }

    public Task UpdateGastoAsync(Gasto gasto)
    {
        context.Gastos.Update(gasto);
        return Task.CompletedTask;
    }

    public Task DeleteGastoAsync(Gasto gasto)
    {
        context.Gastos.Remove(gasto);
        return Task.CompletedTask;
    }

    // ========================================================================
    // Regla de Negocio: Evitar Comprobantes Duplicados.
    // Verifica en la base de datos si ya existe un gasto con el mismo proveedor
    // y el mismo número de factura.
    // ========================================================================
    public async Task<bool> ExisteGastoDuplicadoAsync(string proveedor, string numeroFactura)
    {
        // Convertimos a minúsculas para una comparación case-insensitive
        return await context.Gastos.AnyAsync(g => 
            g.Proveedor.ToLower() == proveedor.ToLower() && 
            g.NumeroFactura == numeroFactura);
    }
    
    public async Task<IEnumerable<Gasto>> GetGastosByUsuarioIdAsync(Guid usuarioId)
    {
        return await context.Gastos
            .Where(g => g.UsuarioId == usuarioId && g.DeletedAt == null)
            .OrderByDescending(g => g.FechaEmision)
            .ToListAsync();
    }

    public async Task<IEnumerable<Reserva>> GetReservasByUsuarioIdAsync(Guid usuarioId)
    {
        return await context.Reservas
            .Where(r => r.UsuarioId == usuarioId)
            .OrderByDescending(r => r.FechaInicio)
            .ToListAsync();
    }

    public async Task<Reserva?> GetReservaByIdAsync(Guid id)
    {
        return await context.Reservas.FirstOrDefaultAsync(r => r.ReservaId == id);
    }

    public async Task<ReservaDirecta?> GetReservaDirectaByIdAsync(int id)
    {
        return await context.ReservasDirectas.FirstOrDefaultAsync(r => r.Id == id);
    }

    public Task UpdateReservaAsync(Reserva reserva)
    {
        context.Reservas.Update(reserva);
        return Task.CompletedTask;
    }

    public Task DeleteReservaAsync(Reserva reserva)
    {
        context.Reservas.Remove(reserva);
        return Task.CompletedTask;
    }

    public Task UpdateReservaDirectaAsync(ReservaDirecta reserva)
    {
        context.ReservasDirectas.Update(reserva);
        return Task.CompletedTask;
    }

    public Task DeleteReservaDirectaAsync(ReservaDirecta reserva)
    {
        context.ReservasDirectas.Remove(reserva);
        return Task.CompletedTask;
    }

    public async Task AddAuditoriaAsync(AuditoriaOperacion auditoria)
    {
        await context.AuditoriasOperacion.AddAsync(auditoria);
    }

    public async Task SaveChangesAsync()
    {
        await context.SaveChangesAsync();
    }
}
