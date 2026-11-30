using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;
using SistemaOnline.Data;

namespace SistemaOnline.Services
{
    // Reglas de negocio comunes a toda reservación, la registre el administrador, el mesero
    // o el propio cliente (kiosco / portal): antes cada pantalla validaba cosas distintas.
    public static class ReglasReservacion
    {
        public static readonly string[] EstadosActivos = { "Pendiente", "Confirmada" };
        public static readonly string[] EstadosValidos = { "Pendiente", "Confirmada", "Completada", "Cancelada" };

        // Tiempo que se considera ocupada una mesa por una reservación: dos reservas de la
        // misma mesa con menos de esta diferencia se cruzan.
        public static readonly TimeSpan DuracionReserva = TimeSpan.FromHours(2);

        public static async Task ValidarAsync(APPDBContext db, ModelStateDictionary modelState,
            DateTime? fechaHora, int numeroPersonas, int idMesa, string estado, int idReservacionActual = 0)
        {
            if (!EstadosValidos.Contains(estado))
                modelState.AddModelError("Estado_Reservacion", "Selecciona un estado de reservación válido.");

            var mesa = await db.Mesas.FirstOrDefaultAsync(m => m.ID_Mesa == idMesa);
            if (mesa == null || fechaHora == null) return;

            if (numeroPersonas > mesa.Capacidad)
                modelState.AddModelError("Numero_Personas", $"La mesa {mesa.Numero_Mesa} tiene capacidad para {mesa.Capacidad} persona(s).");

            // Solo una reserva activa ocupa la mesa; una cancelada o completada no choca.
            if (!EstadosActivos.Contains(estado)) return;
            DateTime desde = fechaHora.Value - DuracionReserva;
            DateTime hasta = fechaHora.Value + DuracionReserva;
            bool cruce = await db.Reservaciones.AnyAsync(r =>
                r.ID_Mesa == idMesa && r.ID_Reservacion != idReservacionActual &&
                EstadosActivos.Contains(r.Estado_Reservacion) &&
                r.Fecha_Hora > desde && r.Fecha_Hora < hasta);
            if (cruce)
                modelState.AddModelError("Fecha_Hora", $"La mesa {mesa.Numero_Mesa} ya tiene otra reservación cerca de esa hora (se reserva por {DuracionReserva.TotalHours:0} horas).");
        }

        // Ocasión y notas son opcionales en los formularios, pero sus columnas no admiten
        // NULL: se guardan con un valor por defecto en lugar de fallar al grabar.
        public static string Ocasion(string? valor) => string.IsNullOrWhiteSpace(valor) ? "Ninguna" : valor.Trim();
        public static string Notas(string? valor) => string.IsNullOrWhiteSpace(valor) ? "" : valor.Trim();
    }
}
