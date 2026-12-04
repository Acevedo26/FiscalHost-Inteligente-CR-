namespace FiscalHost.Api.CR.Services;

public class NotificacionService(ILogger<NotificacionService> logger) : INotificacionService
{
    // DEUDA TÉCNICA (HU-003): el envío real de email está pendiente de implementar.
    // Integrar con proveedor transaccional (AWS SES, SendGrid).
    // Issue de seguimiento: pendiente de crear en GitHub Projects bajo etiqueta `feature`.
    //
    // LIMITACIÓN CONOCIDA: este stub NO envía nada; solo registra en el log y
    // completa la tarea. Por eso EnviarAlertasPendientesAsync marca la alerta como
    // ENVIADA aunque el correo nunca salió. Las alertas con canal PLATAFORMA sí son
    // visibles dentro del sistema porque se persisten. Hasta integrar un proveedor
    // real, no confiar en el estado ENVIADA como confirmación de entrega externa.
    public Task NotificarAsync(string anfitrionId, string mensaje)
    {
        logger.LogInformation("[NOTIFICACIÓN PENDIENTE] AnfitrionId={AnfitrionId} | {Mensaje}", anfitrionId, mensaje);
        return Task.CompletedTask;
    }
}
