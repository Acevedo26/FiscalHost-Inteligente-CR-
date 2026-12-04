using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FiscalHost.Api.CR.Migrations
{
    /// <inheritdoc />
    public partial class BackfillReservaDirectaYNormalizarGastos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. Migrar los ingresos manuales históricos de `reserva_directa` a la
            //    tabla canónica `reserva`, que es la que leen dashboard, cálculo
            //    fiscal, borrador y listado de ingresos.
            //
            //    El `reserva_id` se deriva de forma determinista del Id original y
            //    `referencia_plataforma` actúa como marca de idempotencia: si la
            //    migración se vuelve a ejecutar no duplica filas.
            migrationBuilder.Sql("""
                INSERT INTO fiscalhost_db.reserva (
                    reserva_id, usuario_id, propiedad_id, importacion_id,
                    fecha_inicio, fecha_fin, nombre_huesped,
                    monto_bruto, moneda, tipo_cambio, monto_colones,
                    clasificacion_fiscal, monto_gravado, monto_exento,
                    monto_iva_calculado, retencion_extranjera,
                    plataforma_origen, fuente_registro, referencia_plataforma,
                    fue_reclasificada,
                    periodo_fiscal_anio, periodo_fiscal_mes,
                    estado, metadata
                )
                SELECT
                    (md5('reserva_directa:' || rd."Id"))::uuid,
                    rd."AnfitrionId"::uuid,
                    NULL,
                    NULL,
                    rd."FechaReserva",
                    rd."FechaReserva",
                    rd."Huesped",
                    rd."Monto",
                    0,      -- TipoMoneda.CRC
                    1,      -- tipo de cambio
                    rd."Monto",
                    0,      -- ClasificacionFiscal.GRAVADO
                    rd."Monto",
                    0,
                    ROUND(rd."Monto" * 0.13, 2),
                    0,
                    3,      -- PlataformaOrigen.DIRECTA
                    1,      -- FuenteRegistro.MANUAL
                    'reserva_directa:' || rd."Id",
                    false,
                    EXTRACT(YEAR FROM rd."FechaReserva")::smallint,
                    EXTRACT(MONTH FROM rd."FechaReserva")::smallint,
                    'CONFIRMADA',
                    '{}'::jsonb
                FROM fiscalhost_db.reserva_directa rd
                WHERE rd."AnfitrionId" ~ '^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$'
                  AND NOT EXISTS (
                      SELECT 1
                      FROM fiscalhost_db.reserva r
                      WHERE r.referencia_plataforma = 'reserva_directa:' || rd."Id"
                  );
                """);

            // 2. Normalizar los gastos creados por el flujo manual anterior, que
            //    no guardaba monto_colones, período fiscal ni fuente de registro,
            //    y quedaban en estado PENDIENTE (lo que bloquea el cálculo de IVA).
            //
            //    Solo se tocan filas con los campos derivados en cero, que son las
            //    que produce ese flujo. Un gasto sin comprobante no acredita IVA.
            migrationBuilder.Sql("""
                UPDATE fiscalhost_db.gasto
                SET
                    monto_colones = monto_total,
                    tipo_cambio = COALESCE(tipo_cambio, 1),
                    periodo_fiscal_anio = EXTRACT(YEAR FROM fecha_emision)::smallint,
                    periodo_fiscal_mes = EXTRACT(MONTH FROM fecha_emision)::smallint,
                    fuente_registro = 1,       -- FuenteRegistro.MANUAL
                    estado_validacion = 1,     -- EstadoValidacion.VALIDO
                    es_credito_fiscal_valido = (evidencia_url IS NOT NULL),
                    updated_at = now()
                WHERE monto_colones = 0
                  AND periodo_fiscal_anio = 0
                  AND periodo_fiscal_mes = 0;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Solo se revierte la migración de reservas (las filas insertadas
            // llevan la marca). La normalización de gastos no se revierte porque
            // dejaría datos fiscales inconsistentes.
            migrationBuilder.Sql("""
                DELETE FROM fiscalhost_db.reserva
                WHERE referencia_plataforma LIKE 'reserva_directa:%';
                """);
        }
    }
}
