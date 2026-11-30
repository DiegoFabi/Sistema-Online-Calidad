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
    [Authorize(Roles = "Administrador,Cajero")]
    public class PagoController : Controller
    {
        private readonly APPDBContext _context;
        public PagoController(APPDBContext context)
        {
            _context = context;
        }

        [HttpGet]
        public async Task<IActionResult> Lista(DateTime? desde, DateTime? hasta, string? metodo, string? estado, int page = 1, int pageSize = PaginationExtensions.DefaultPageSize)
        {
            var estadosPago = new List<string> { "Pagado", "Pendiente", "Anulado" };
            metodo = FiltroReporteVM.Permitido(metodo, FiltroReporteVM.MetodosPago);
            estado = FiltroReporteVM.Permitido(estado, estadosPago);
            var filtro = new FiltroReporteVM
            {
                Controlador = "Pago", Accion = nameof(Lista), Desde = desde, Hasta = hasta, Metodo = metodo, Estado = estado,
                Metodos = FiltroReporteVM.MetodosPago, Estados = estadosPago, EtiquetaTotal = "Total cobrado"
            };
            var (ini, fin) = filtro.Rango();
            IQueryable<Pago> filtrados = _context.Pagos;
            if (ini.HasValue) filtrados = filtrados.Where(p => p.Fecha_Hora_Pago >= ini);
            if (fin.HasValue) filtrados = filtrados.Where(p => p.Fecha_Hora_Pago < fin);
            if (!string.IsNullOrEmpty(metodo)) filtrados = filtrados.Where(p => p.Metodo_Pago == metodo);
            if (!string.IsNullOrEmpty(estado)) filtrados = filtrados.Where(p => p.Estado == estado);
            filtro.Total = await filtrados.Where(p => p.Estado == "Pagado").SumAsync(p => (decimal?)p.Monto) ?? 0;
            ViewBag.Filtro = filtro;

            var query = filtrados
                .Include(p => p.Pedido).ThenInclude(ped => ped.Mesa_Restaurante)
                .OrderByDescending(p => p.Fecha_Hora_Pago);

            var resultado = await query.ToPagedListAsync(page, pageSize);
            var items = resultado.Items.Select(p => new PagoVM
            {
                ID_Pago = p.ID_Pago,
                Fecha_Hora_Pago = p.Fecha_Hora_Pago,
                Monto = p.Monto,
                Metodo_Pago = p.Metodo_Pago,
                Detalles_Tarjeta = p.Detalles_Tarjeta,
                Estado = p.Estado,
                ID_Pedido = p.ID_Pedido,
                PedidoInfo = PedidoResumen.Resumen(p.Pedido)
            }).ToList();

            ViewBag.Page = resultado.Page;
            ViewBag.PageSize = resultado.PageSize;
            ViewBag.TotalPages = resultado.TotalPages;
            ViewBag.TotalCount = resultado.TotalCount;
            return View(items);
        }

        [HttpGet]
        public async Task<IActionResult> Nuevo()
        {
            if (!await _context.Pedidos.AnyAsync())
            {
                ViewData["Msg"] = "Debes registrar al menos un Pedido antes de registrar Pagos.";
                return View("~/Views/Negocio/Advertencia.cshtml");
            }

            PagoVM modelo = new PagoVM
            {
                Fecha_Hora_Pago = DateTime.Now,
                PedidosDisponibles = await ObtenerPedidos()
            };
            return View(modelo);
        }

        [HttpPost]
        public async Task<IActionResult> Nuevo(PagoVM modelo)
        {
            // Nunca confiar en el estado que llega del formulario: se vuelve a revisar
            // el pedido en la BD para no registrar un pago duplicado sobre uno ya cobrado.
            var pedido = await _context.Pedidos.FirstOrDefaultAsync(p => p.ID_Pedido == modelo.ID_Pedido);
            if (pedido == null)
                ModelState.AddModelError(nameof(modelo.ID_Pedido), "El pedido seleccionado no existe.");
            else if (pedido.Estado_Pedido == "Pagado" || await _context.Pagos.AnyAsync(p => p.ID_Pedido == modelo.ID_Pedido && p.Estado != "Anulado"))
                ModelState.AddModelError(nameof(modelo.ID_Pedido), "Este pedido ya fue cobrado, no se puede registrar otro pago.");
            else if (pedido.Estado_Pedido == "Cancelado")
                ModelState.AddModelError(nameof(modelo.ID_Pedido), "No se puede cobrar un pedido cancelado.");
            else if (modelo.Estado == "Pagado" && modelo.Monto < pedido.Total)
                ModelState.AddModelError(nameof(modelo.Monto), $"El monto no puede ser menor al total del pedido ({pedido.Total:C2}).");
            if (!Comprobante_PagoVM.MetodosPago.Any(m => m.Value == modelo.Metodo_Pago))
                ModelState.AddModelError(nameof(modelo.Metodo_Pago), "Selecciona un método de pago válido.");

            if (!ModelState.IsValid)
            {
                modelo.PedidosDisponibles = await ObtenerPedidos();
                return View(modelo);
            }

            Pago pago = new Pago
            {
                Fecha_Hora_Pago = modelo.Fecha_Hora_Pago!.Value,
                Monto = modelo.Monto,
                Metodo_Pago = modelo.Metodo_Pago,
                Detalles_Tarjeta = modelo.Detalles_Tarjeta,
                Estado = modelo.Estado,
                ID_Pedido = modelo.ID_Pedido
            };
            await _context.Pagos.AddAsync(pago);
            // Un pago completado cierra el pedido igual que el cobro desde Caja: queda Pagado
            // y, si la mesa ya no tiene otro pedido activo, se libera.
            if (modelo.Estado == "Pagado")
            {
                pedido!.Estado_Pedido = "Pagado";
                var activos = new[] { "Pendiente", "En Cocina", "Preparando", "Listo" };
                var mesa = await _context.Mesas.FindAsync(pedido.ID_Mesa);
                if (mesa != null && mesa.Estado == "Ocupada" &&
                    !await _context.Pedidos.AnyAsync(p => p.ID_Mesa == pedido.ID_Mesa && p.ID_Pedido != pedido.ID_Pedido && activos.Contains(p.Estado_Pedido)))
                    mesa.Estado = "Libre";
            }
            await _context.SaveChangesAsync();

            AuditoriaStore.Registrar(User, "Registro de pago", "Pago",
                $"Se registró el pago #{pago.ID_Pago} del Pedido #{pago.ID_Pedido} por {pago.Monto:C2} ({pago.Metodo_Pago}).");

            return RedirectToAction(nameof(Lista));
        }

        [HttpGet]
        public async Task<IActionResult> Editar(int id)
        {
            Pago? pago = await _context.Pagos.FirstOrDefaultAsync(p => p.ID_Pago == id);
            if (pago == null) return NotFound();
            PagoVM modelo = new PagoVM
            {
                ID_Pago = pago.ID_Pago,
                Fecha_Hora_Pago = pago.Fecha_Hora_Pago,
                Monto = pago.Monto,
                Metodo_Pago = pago.Metodo_Pago,
                Detalles_Tarjeta = pago.Detalles_Tarjeta,
                Estado = pago.Estado,
                ID_Pedido = pago.ID_Pedido,
                PedidosDisponibles = await ObtenerPedidos()
            };
            return View(modelo);
        }

        [HttpPost]
        public async Task<IActionResult> Editar(PagoVM modelo)
        {
            var existente = await _context.Pagos.AsNoTracking().FirstOrDefaultAsync(p => p.ID_Pago == modelo.ID_Pago);
            if (existente == null) return NotFound();
            // El pago no se puede mover a otro pedido.
            modelo.ID_Pedido = existente.ID_Pedido;
            ModelState.Remove(nameof(modelo.ID_Pedido));
            if (!Comprobante_PagoVM.MetodosPago.Any(m => m.Value == modelo.Metodo_Pago))
                ModelState.AddModelError(nameof(modelo.Metodo_Pago), "Selecciona un método de pago válido.");
            if (!ModelState.IsValid)
            {
                modelo.PedidosDisponibles = await ObtenerPedidos();
                return View(modelo);
            }

            Pago pago = await _context.Pagos.FirstAsync(p => p.ID_Pago == modelo.ID_Pago);
            pago.Fecha_Hora_Pago = modelo.Fecha_Hora_Pago!.Value;
            pago.Monto = modelo.Monto;
            pago.Metodo_Pago = modelo.Metodo_Pago;
            pago.Detalles_Tarjeta = modelo.Detalles_Tarjeta;
            pago.Estado = modelo.Estado;
            pago.ID_Pedido = modelo.ID_Pedido;
            _context.Pagos.Update(pago);
            await _context.SaveChangesAsync();
            return RedirectToAction(nameof(Lista));
        }

        [HttpGet]
        public async Task<ActionResult> Eliminar(int id)
        {
            var pago = await _context.Pagos.Include(p => p.Pedido).FirstAsync(p => p.ID_Pago == id);
            if (pago.Pedido?.Estado_Pedido == "Pagado")
            {
                TempData["Error"] = "No se puede eliminar un pago cuyo pedido ya está en estado Pagado.";
                return RedirectToAction(nameof(Lista));
            }
            _context.Pagos.Remove(pago);
            await _context.SaveChangesAsync();
            return RedirectToAction(nameof(Lista));
        }

        private async Task<List<SelectListItem>> ObtenerPedidos()
        {
            var estados = new[] { "Pendiente", "En Cocina", "Preparando", "Listo", "Entregado" };
            var lista = await _context.Pedidos
                .Where(p => estados.Contains(p.Estado_Pedido))
                .Select(p => new SelectListItem
                {
                    Value = p.ID_Pedido.ToString(),
                    Text = "Pedido #" + p.ID_Pedido + " - " + p.Estado_Pedido
                }).ToListAsync();
            return lista;
        }
    }
}