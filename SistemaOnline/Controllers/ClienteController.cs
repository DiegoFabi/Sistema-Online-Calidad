using Microsoft.AspNetCore.Authorization;
using SistemaOnline.Data;
using SistemaOnline.Models;
using SistemaOnline.ViewModels;
using SistemaOnline.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace SistemaOnline.Controllers
{
    [Authorize(Roles = "Administrador,Cajero")]
    public class ClienteController : Controller
    {
        private readonly APPDBContext _context;
        public ClienteController(APPDBContext context)
        {
            _context = context;
        }
        [HttpGet]
        public async Task<IActionResult> Lista(int page = 1, int pageSize = PaginationExtensions.DefaultPageSize)
        {
            var query = _context.Clientes.OrderBy(c => c.ID_Cliente).Select(c => new ClienteVM
            {
                ID_Cliente = c.ID_Cliente,
                Nombre = c.Nombre,
                Apellidos = c.Apellidos,
                Telefono = c.Telefono,
                Email = c.Email,
                Fecha_Nacimiento = c.Fecha_Nacimiento,
                Direccion = c.Direccion,
                DNI = c.DNI,
                RUC = c.RUC
            });

            var resultado = await query.ToPagedListAsync(page, pageSize);
            ViewBag.Page = resultado.Page;
            ViewBag.PageSize = resultado.PageSize;
            ViewBag.TotalPages = resultado.TotalPages;
            ViewBag.TotalCount = resultado.TotalCount;
            return View(resultado.Items);
        }

        // DNI, RUC y correo son opcionales, pero si se ingresan no pueden repetirse:
        // identifican al cliente al emitir boletas/facturas y al vincular su cuenta.
        private async Task ValidarDuplicados(ClienteVM modelo)
        {
            if (!string.IsNullOrWhiteSpace(modelo.DNI) && await _context.Clientes.AnyAsync(c => c.DNI == modelo.DNI && c.ID_Cliente != modelo.ID_Cliente))
                ModelState.AddModelError(nameof(modelo.DNI), "Ya existe un cliente registrado con ese DNI.");
            if (!string.IsNullOrWhiteSpace(modelo.RUC) && await _context.Clientes.AnyAsync(c => c.RUC == modelo.RUC && c.ID_Cliente != modelo.ID_Cliente))
                ModelState.AddModelError(nameof(modelo.RUC), "Ya existe un cliente registrado con ese RUC.");
            if (!string.IsNullOrWhiteSpace(modelo.Email) && await _context.Clientes.AnyAsync(c => c.Email == modelo.Email && c.ID_Cliente != modelo.ID_Cliente))
                ModelState.AddModelError(nameof(modelo.Email), "Ya existe un cliente registrado con ese correo.");
            if (modelo.Fecha_Nacimiento.HasValue && modelo.Fecha_Nacimiento.Value.Date > DateTime.Today)
                ModelState.AddModelError(nameof(modelo.Fecha_Nacimiento), "La fecha de nacimiento no puede ser futura.");
        }

        // Los campos opcionales que llegan vacíos se guardan como NULL, no como texto vacío.
        private static string? Limpio(string? valor) => string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();

        [HttpGet]
        public IActionResult Nuevo()
        {
            return View(new ClienteVM());
        }
        [HttpPost]
        public async Task<IActionResult> Nuevo(ClienteVM modelo)
        {
            await ValidarDuplicados(modelo);
            if (!ModelState.IsValid)
            {
                return View(modelo);
            }

            Cliente cliente = new Cliente
            {
                Nombre = modelo.Nombre,
                Apellidos = modelo.Apellidos,
                Telefono = Limpio(modelo.Telefono),
                Email = Limpio(modelo.Email),
                Fecha_Nacimiento = modelo.Fecha_Nacimiento,
                Direccion = Limpio(modelo.Direccion),
                DNI = Limpio(modelo.DNI),
                RUC = modelo.RUC
            };
            await _context.Clientes.AddAsync(cliente);
            await _context.SaveChangesAsync();
            return RedirectToAction(nameof(Lista));
        }
        [HttpGet]
        public async Task<IActionResult> Editar(int id)
        {
            Cliente? cliente = await _context.Clientes.FirstOrDefaultAsync(c => c.ID_Cliente == id);
            if (cliente == null) return NotFound();
            ClienteVM modelo = new ClienteVM
            {
                ID_Cliente = cliente.ID_Cliente,
                Nombre = cliente.Nombre,
                Apellidos = cliente.Apellidos,
                Telefono = cliente.Telefono,
                Email = cliente.Email,
                Fecha_Nacimiento = cliente.Fecha_Nacimiento,
                Direccion = cliente.Direccion,
                DNI = cliente.DNI,
                RUC = cliente.RUC
            };
            return View(modelo);
        }
        [HttpPost]
        public async Task<IActionResult> Editar(ClienteVM modelo)
        {
            await ValidarDuplicados(modelo);
            if (!ModelState.IsValid)
            {
                return View(modelo);
            }

            Cliente? cliente = await _context.Clientes.FirstOrDefaultAsync(c => c.ID_Cliente == modelo.ID_Cliente);
            if (cliente == null) return NotFound();
            cliente.Nombre = modelo.Nombre;
            cliente.Apellidos = modelo.Apellidos;
            cliente.Telefono = Limpio(modelo.Telefono);
            cliente.Email = Limpio(modelo.Email);
            cliente.Fecha_Nacimiento = modelo.Fecha_Nacimiento;
            cliente.Direccion = Limpio(modelo.Direccion);
            cliente.DNI = Limpio(modelo.DNI);
            cliente.RUC = Limpio(modelo.RUC);
            _context.Clientes.Update(cliente);
            await _context.SaveChangesAsync();
            return RedirectToAction(nameof(Lista));
        }
        [HttpGet]
        public async Task<ActionResult> Eliminar(int id)
        {
            if (await _context.Reservaciones.AnyAsync(r => r.ID_Cliente == id))
            {
                TempData["Error"] = "No se puede eliminar un cliente que tiene reservaciones asociadas.";
                return RedirectToAction(nameof(Lista));
            }
            // El pedido conserva al cliente (FK Pedidos.ID_Cliente): borrarlo fallaría en la BD.
            if (await _context.Pedidos.AnyAsync(p => p.ID_Cliente == id))
            {
                TempData["Error"] = "No se puede eliminar un cliente que tiene pedidos asociados.";
                return RedirectToAction(nameof(Lista));
            }
            Cliente? cliente = await _context.Clientes.FirstOrDefaultAsync(c => c.ID_Cliente == id);
            if (cliente == null) return NotFound();
            _context.Clientes.Remove(cliente);
            await _context.SaveChangesAsync();
            return RedirectToAction(nameof(Lista));
        }
    }
}