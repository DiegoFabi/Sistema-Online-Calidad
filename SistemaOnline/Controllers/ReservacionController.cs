using Microsoft.AspNetCore.Authorization;
using SistemaOnline.Data;
using SistemaOnline.Models;
using SistemaOnline.ViewModels;
using SistemaOnline.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace SistemaOnline.Controllers
{
    [Authorize(Roles = "Administrador")]
    public class ReservacionController : Controller
    {
        private readonly APPDBContext _context;
        private static readonly string[] EstadosReservaActiva = { "Pendiente", "Confirmada" };

        public ReservacionController(APPDBContext context)
        {
            _context = context;
        }

        [HttpGet]
        public async Task<IActionResult> Lista(int page = 1, int pageSize = PaginationExtensions.DefaultPageSize)
        {
            var query = _context.Reservaciones
                .Include(r => r.Cliente)
                .Include(r => r.Mesa_Restaurante)
                .OrderBy(r => r.ID_Reservacion)
                .Select(r => new ReservacionVM
                {
                    ID_Reservacion = r.ID_Reservacion,
                    Fecha_Hora = r.Fecha_Hora,
                    Numero_Personas = r.Numero_Personas,
                    Ocasion_Especial = r.Ocasion_Especial,
                    Estado_Reservacion = r.Estado_Reservacion,
                    Notas = r.Notas,
                    ID_Cliente = r.ID_Cliente,
                    ID_Mesa = r.ID_Mesa,
                    ClienteNombre = $"{r.Cliente.Nombre} {r.Cliente.Apellidos}",
                    MesaNumero = "Mesa " + r.Mesa_Restaurante.Numero_Mesa
                });

            var resultado = await query.ToPagedListAsync(page, pageSize);
            ViewBag.Page = resultado.Page;
            ViewBag.PageSize = resultado.PageSize;
            ViewBag.TotalPages = resultado.TotalPages;
            ViewBag.TotalCount = resultado.TotalCount;
            return View(resultado.Items);
        }

        [HttpGet]
        public async Task<IActionResult> Nuevo()
        {
            // El cliente se puede buscar o registrar desde el mismo formulario; solo hacen falta mesas.
            if (!await _context.Mesas.AnyAsync())
            {
                ViewData["Msg"] = "Debes registrar al menos una Mesa antes de crear una Reservación.";
                return View("~/Views/Negocio/Advertencia.cshtml");
            }

            ReservacionVM modelo = new ReservacionVM
            {
                Fecha_Hora = DateTime.Now,
                MesasDisponibles = await ObtenerMesas()
            };
            return View(modelo);
        }

        [HttpPost]
        public async Task<IActionResult> Nuevo(ReservacionVM modelo)
        {
            // Una reservación nueva siempre empieza Pendiente (la vista solo ofrece ese estado).
            modelo.Estado_Reservacion = "Pendiente";
            ModelState.Remove(nameof(modelo.Estado_Reservacion));

            if (modelo.Fecha_Hora <= DateTime.Now)
                ModelState.AddModelError(nameof(modelo.Fecha_Hora), "La reservación debe ser para una fecha y hora futura.");

            if (!await _context.Clientes.AnyAsync(c => c.ID_Cliente == modelo.ID_Cliente))
                ModelState.AddModelError(nameof(modelo.ID_Cliente), "Selecciona un cliente válido.");
            if (!await _context.Mesas.AnyAsync(m => m.ID_Mesa == modelo.ID_Mesa))
                ModelState.AddModelError(nameof(modelo.ID_Mesa), "Selecciona una mesa válida.");
            await ReglasReservacion.ValidarAsync(_context, ModelState, modelo.Fecha_Hora, modelo.Numero_Personas, modelo.ID_Mesa, modelo.Estado_Reservacion);

            if (!ModelState.IsValid)
            {
                modelo.ClienteNombre = await NombreCliente(modelo.ID_Cliente);
                modelo.MesasDisponibles = await ObtenerMesas();
                return View(modelo);
            }

            Reservacion reservacion = new Reservacion
            {
                Fecha_Hora = modelo.Fecha_Hora!.Value,
                Numero_Personas = modelo.Numero_Personas,
                Ocasion_Especial = ReglasReservacion.Ocasion(modelo.Ocasion_Especial),
                Estado_Reservacion = modelo.Estado_Reservacion,
                Notas = ReglasReservacion.Notas(modelo.Notas),
                ID_Cliente = modelo.ID_Cliente,
                ID_Mesa = modelo.ID_Mesa
            };
            await _context.Reservaciones.AddAsync(reservacion);
            await _context.SaveChangesAsync();

            // Marca la mesa como Reservada para que deje de ofrecerse como libre
            // (Kiosco.Reservaciones() solo muestra mesas con Estado == "Libre").
            if (EstadosReservaActiva.Contains(reservacion.Estado_Reservacion))
            {
                await MarcarMesaReservada(reservacion.ID_Mesa);
            }

            return RedirectToAction(nameof(Lista));
        }

        [HttpGet]
        public async Task<IActionResult> Editar(int id)
        {
            Reservacion? reservacion = await _context.Reservaciones.FirstOrDefaultAsync(r => r.ID_Reservacion == id);
            if (reservacion == null) return NotFound();
            ReservacionVM modelo = new ReservacionVM
            {
                ID_Reservacion = reservacion.ID_Reservacion,
                Fecha_Hora = reservacion.Fecha_Hora,
                Numero_Personas = reservacion.Numero_Personas,
                Ocasion_Especial = reservacion.Ocasion_Especial,
                Estado_Reservacion = reservacion.Estado_Reservacion,
                Notas = reservacion.Notas,
                ID_Cliente = reservacion.ID_Cliente,
                ID_Mesa = reservacion.ID_Mesa,
                ClienteNombre = await NombreCliente(reservacion.ID_Cliente),
                MesasDisponibles = await ObtenerMesas()
            };
            return View(modelo);
        }

        [HttpPost]
        public async Task<IActionResult> Editar(ReservacionVM modelo)
        {
            Reservacion? existente = await _context.Reservaciones.AsNoTracking().FirstOrDefaultAsync(r => r.ID_Reservacion == modelo.ID_Reservacion);
            if (existente == null) return NotFound();
            // Una reserva pasada se puede cerrar (Completada/Cancelada) sin cambiar su fecha;
            // solo se exige fecha futura si sigue activa y se le cambió la fecha.
            if (EstadosReservaActiva.Contains(modelo.Estado_Reservacion) && modelo.Fecha_Hora != existente.Fecha_Hora && modelo.Fecha_Hora <= DateTime.Now)
                ModelState.AddModelError(nameof(modelo.Fecha_Hora), "La reservación debe ser para una fecha y hora futura.");

            if (!await _context.Clientes.AnyAsync(c => c.ID_Cliente == modelo.ID_Cliente))
                ModelState.AddModelError(nameof(modelo.ID_Cliente), "Selecciona un cliente válido.");
            if (!await _context.Mesas.AnyAsync(m => m.ID_Mesa == modelo.ID_Mesa))
                ModelState.AddModelError(nameof(modelo.ID_Mesa), "Selecciona una mesa válida.");
            await ReglasReservacion.ValidarAsync(_context, ModelState, modelo.Fecha_Hora, modelo.Numero_Personas, modelo.ID_Mesa, modelo.Estado_Reservacion, modelo.ID_Reservacion);

            if (!ModelState.IsValid)
            {
                modelo.ClienteNombre = await NombreCliente(modelo.ID_Cliente);
                modelo.MesasDisponibles = await ObtenerMesas();
                return View(modelo);
            }

            Reservacion reservacion = await _context.Reservaciones.FirstAsync(r => r.ID_Reservacion == modelo.ID_Reservacion);
            int mesaAnterior = reservacion.ID_Mesa;
            reservacion.Fecha_Hora = modelo.Fecha_Hora!.Value;
            reservacion.Numero_Personas = modelo.Numero_Personas;
            reservacion.Ocasion_Especial = ReglasReservacion.Ocasion(modelo.Ocasion_Especial);
            reservacion.Estado_Reservacion = modelo.Estado_Reservacion;
            reservacion.Notas = ReglasReservacion.Notas(modelo.Notas);
            reservacion.ID_Cliente = modelo.ID_Cliente;
            reservacion.ID_Mesa = modelo.ID_Mesa;
            _context.Reservaciones.Update(reservacion);
            await _context.SaveChangesAsync();

            // Mantiene el Estado de la(s) mesa(s) consistente si cambio de mesa o de estado
            if (mesaAnterior != modelo.ID_Mesa)
            {
                await LiberarMesaSiSinReservasActivas(mesaAnterior);
            }
            if (EstadosReservaActiva.Contains(modelo.Estado_Reservacion))
            {
                await MarcarMesaReservada(modelo.ID_Mesa);
            }
            else
            {
                await LiberarMesaSiSinReservasActivas(modelo.ID_Mesa);
            }

            return RedirectToAction(nameof(Lista));
        }

        [HttpGet]
        public async Task<ActionResult> Eliminar(int id)
        {
            Reservacion? reservacion = await _context.Reservaciones.FirstOrDefaultAsync(r => r.ID_Reservacion == id);
            if (reservacion == null) return NotFound();
            int mesaId = reservacion.ID_Mesa;
            _context.Reservaciones.Remove(reservacion);
            await _context.SaveChangesAsync();

            await LiberarMesaSiSinReservasActivas(mesaId);

            return RedirectToAction(nameof(Lista));
        }

        // Marca la mesa como Reservada solo si estaba Libre (nunca pisa un estado Ocupada
        // de un pedido en curso).
        private async Task MarcarMesaReservada(int mesaId)
        {
            var mesa = await _context.Mesas.FindAsync(mesaId);
            if (mesa != null && mesa.Estado == "Libre")
            {
                mesa.Estado = "Reservada";
                await _context.SaveChangesAsync();
            }
        }

        // Libera la mesa (vuelve a Libre) solo si no queda ninguna otra reservacion activa
        // sobre ella y su estado actual es Reservada (nunca pisa un estado Ocupada).
        private async Task LiberarMesaSiSinReservasActivas(int mesaId)
        {
            bool tieneOtrasReservasActivas = await _context.Reservaciones
                .AnyAsync(r => r.ID_Mesa == mesaId && EstadosReservaActiva.Contains(r.Estado_Reservacion));
            if (tieneOtrasReservasActivas)
            {
                return;
            }

            var mesa = await _context.Mesas.FindAsync(mesaId);
            if (mesa != null && mesa.Estado == "Reservada")
            {
                mesa.Estado = "Libre";
                await _context.SaveChangesAsync();
            }
        }

        // Nombre del cliente elegido, para mostrarlo en el buscador al editar o al volver
        // con errores (el formulario ya no carga la lista completa de clientes).
        private async Task<string?> NombreCliente(int? idCliente)
        {
            if (idCliente is not > 0) return null;
            return await _context.Clientes.Where(c => c.ID_Cliente == idCliente)
                .Select(c => ((c.Nombre ?? "") + " " + (c.Apellidos ?? "")).Trim()).FirstOrDefaultAsync();
        }

        private async Task<List<SelectListItem>> ObtenerMesas()
        {
            var lista = await _context.Mesas.Select(m => new SelectListItem
            {
                Value = m.ID_Mesa.ToString(),
                Text = "Mesa " + m.Numero_Mesa
            }).ToListAsync();
            return lista;
        }
    }
}