using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SistemaOnline.Data;
using SistemaOnline.Models;
using SistemaOnline.Services;
using SistemaOnline.ViewModels;

namespace SistemaOnline.Controllers
{
    // Búsqueda de clientes para los formularios (pedido, reservación). Reemplaza a los
    // desplegables con todos los clientes, inmanejables cuando hay cientos o miles:
    // se busca por nombre, apellido, DNI o RUC y solo se devuelven unas pocas coincidencias.
    // Si se escribe un DNI que no está registrado, se consulta su nombre (RENIEC) y se
    // ofrece agregarlo como cliente nuevo.
    [Authorize(Roles = "Administrador,Mesero,Cajero")]
    public class BuscarClienteController : Controller
    {
        private const int MaxResultados = 8;
        private readonly APPDBContext _context;

        public BuscarClienteController(APPDBContext context)
        {
            _context = context;
        }

        [HttpGet]
        public async Task<IActionResult> Buscar(string? q, [FromServices] ConsultaDocumentoService consulta)
        {
            string? texto = FiltroReporteVM.TextoBusqueda(q);
            if (texto == null || texto.Length < 2)
                return Json(new { resultados = Array.Empty<object>(), nuevo = (object?)null, mensaje = (string?)null });

            var palabras = texto.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            IQueryable<Cliente> consultaClientes = _context.Clientes.AsNoTracking();
            foreach (var palabra in palabras)
            {
                string p = palabra;
                consultaClientes = consultaClientes.Where(c =>
                    (c.Nombre != null && c.Nombre.Contains(p)) || (c.Apellidos != null && c.Apellidos.Contains(p)) ||
                    (c.DNI != null && c.DNI.StartsWith(p)) || (c.RUC != null && c.RUC.StartsWith(p)));
            }
            var resultados = await consultaClientes
                .OrderBy(c => c.Nombre).ThenBy(c => c.Apellidos)
                .Take(MaxResultados)
                .Select(c => new { id = c.ID_Cliente, texto = ((c.Nombre ?? "") + " " + (c.Apellidos ?? "")).Trim(), dni = c.DNI, ruc = c.RUC })
                .ToListAsync();

            // DNI completo que no está registrado: se busca su nombre para ofrecer agregarlo.
            object? nuevo = null;
            string? mensaje = null;
            if (ConsultaDocumentoService.DniValido(texto) && !resultados.Any(r => r.dni == texto))
            {
                var r = await consulta.BuscarAsync("dni", texto);
                if (r.Encontrado) nuevo = new { dni = texto, nombre = r.Nombre };
                else { nuevo = new { dni = texto, nombre = (string?)null }; mensaje = r.Mensaje; }
            }
            return Json(new { resultados, nuevo, mensaje });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Agregar(string? dni, string? nombre)
        {
            dni = dni?.Trim();
            nombre = FiltroReporteVM.TextoBusqueda(nombre);
            if (!ConsultaDocumentoService.DniValido(dni))
                return BadRequest(new { mensaje = "El DNI debe tener 8 dígitos." });
            if (nombre == null || nombre.Length < 3)
                return BadRequest(new { mensaje = "Escribe el nombre completo del cliente." });

            var existente = await _context.Clientes.FirstOrDefaultAsync(c => c.DNI == dni);
            if (existente != null)
                return Json(new { id = existente.ID_Cliente, texto = $"{existente.Nombre} {existente.Apellidos}".Trim() });

            // RENIEC devuelve "NOMBRES APELLIDO_PATERNO APELLIDO_MATERNO".
            var partes = nombre.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string nombres = nombre;
            string? apellidos = null;
            if (partes.Length >= 3) { apellidos = string.Join(" ", partes[^2..]); nombres = string.Join(" ", partes[..^2]); }
            else if (partes.Length == 2) { nombres = partes[0]; apellidos = partes[1]; }

            var cliente = new Cliente
            {
                Nombre = nombres.Length > 50 ? nombres[..50] : nombres,
                Apellidos = apellidos != null && apellidos.Length > 50 ? apellidos[..50] : apellidos,
                DNI = dni
            };
            await _context.Clientes.AddAsync(cliente);
            await _context.SaveChangesAsync();
            AuditoriaStore.Registrar(User, "Creación", "Cliente", $"Se registró al cliente '{nombre}' (DNI {dni}) desde un formulario.");
            return Json(new { id = cliente.ID_Cliente, texto = $"{cliente.Nombre} {cliente.Apellidos}".Trim() });
        }
    }
}
