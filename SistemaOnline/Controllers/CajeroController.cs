using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SistemaOnline.Data;
using SistemaOnline.Services;
using SistemaOnline.ViewModels;

namespace SistemaOnline.Controllers
{
    public class CajeroController : Controller
    {
        private readonly APPDBContext _dbcontext;
        public CajeroController(APPDBContext dbContext)
        {
            _dbcontext = dbContext;
        }

        [Authorize(Roles = "Cajero")]
        public async Task<IActionResult> Index(string orden = "desc")
        {
            var hoy = DateTime.Today;
            var manana = hoy.AddDays(1);

            var vm = new CajeroDashboardVM
            {
                TotalRecaudadoHoy = await _dbcontext.Pagos
                    .Where(pg => pg.Fecha_Hora_Pago >= hoy && pg.Fecha_Hora_Pago < manana && pg.Estado == "Pagado")
                    .SumAsync(pg => (decimal?)pg.Monto) ?? 0,
                PagosHoyCount = await _dbcontext.Pagos.CountAsync(pg => pg.Fecha_Hora_Pago >= hoy && pg.Fecha_Hora_Pago < manana),
                PedidosPorCobrar = await _dbcontext.Pedidos.CountAsync(p => p.Estado_Pedido == "Entregado")
            };

            var queryEntregados = _dbcontext.Pedidos
                .Include(p => p.Mesa_Restaurante)
                .Where(p => p.Estado_Pedido == "Entregado");

            vm.PedidosPendientes = orden == "asc"
                ? await queryEntregados.OrderBy(p => p.ID_Pedido).Take(5).ToListAsync()
                : await queryEntregados.OrderByDescending(p => p.ID_Pedido).Take(5).ToListAsync();

            ViewBag.Orden = orden == "asc" ? "asc" : "desc";

            vm.PagosRecientes = await _dbcontext.Pagos
                .Include(pg => pg.Pedido).ThenInclude(p => p.Mesa_Restaurante)
                .OrderByDescending(pg => pg.Fecha_Hora_Pago)
                .Take(6)
                .ToListAsync();

            vm.MetodosPago = await _dbcontext.Pagos
                .Where(pg => pg.Fecha_Hora_Pago >= hoy && pg.Fecha_Hora_Pago < manana)
                .GroupBy(pg => pg.Metodo_Pago)
                .Select(g => new MetodoPagoVM
                {
                    Metodo = g.Key,
                    Total = g.Sum(pg => pg.Monto),
                    Cantidad = g.Count()
                })
                .ToListAsync();

            return View(vm);
        }

        [Authorize(Roles = "Cajero")]
        public async Task<IActionResult> Facturacion(DateTime? desde, DateTime? hasta, string? estado, int page = 1, int pageSize = PaginationExtensions.DefaultPageSize)
        {
            var estadosFacturacion = new List<string> { "Entregado", "Pagado" };
            estado = FiltroReporteVM.Permitido(estado, estadosFacturacion);
            var filtro = new FiltroReporteVM
            {
                Controlador = "Cajero", Accion = nameof(Facturacion), Desde = desde, Hasta = hasta, Estado = estado,
                Estados = estadosFacturacion, EtiquetaTotal = "Total del periodo"
            };
            var (ini, fin) = filtro.Rango();
            var filtrados = _dbcontext.Pedidos.Where(p => p.Estado_Pedido == "Entregado" || p.Estado_Pedido == "Pagado");
            if (ini.HasValue) filtrados = filtrados.Where(p => p.Fecha >= ini);
            if (fin.HasValue) filtrados = filtrados.Where(p => p.Fecha < fin);
            if (!string.IsNullOrEmpty(estado)) filtrados = filtrados.Where(p => p.Estado_Pedido == estado);
            filtro.Total = await filtrados.SumAsync(p => (decimal?)p.Total) ?? 0;
            ViewBag.Filtro = filtro;

            var query = filtrados
                .Include(p => p.Mesa_Restaurante)
                .Include(p => p.Comprobantes_Pago)
                .OrderByDescending(p => p.ID_Pedido);

            var resultado = await query.ToPagedListAsync(page, pageSize);
            ViewBag.Page = resultado.Page;
            ViewBag.PageSize = resultado.PageSize;
            ViewBag.TotalPages = resultado.TotalPages;
            ViewBag.TotalCount = resultado.TotalCount;
            return View(resultado.Items);
        }

        // Única página del panel de Cajero habilitada también para el Administrador
        // (ver _Sidebar.cshtml): se reutiliza esta misma acción/vista, sin duplicar nada.
        [Authorize(Roles = "Cajero,Administrador")]
        public async Task<IActionResult> Pagos(DateTime? fecha, string? metodo, int page = 1, int pageSize = PaginationExtensions.DefaultPageSize)
        {
            var dia = (fecha ?? DateTime.Today).Date;
            var siguienteDia = dia.AddDays(1);

            metodo = FiltroReporteVM.Permitido(metodo, FiltroReporteVM.MetodosPago);
            var delDia = _dbcontext.Pagos.Where(pg => pg.Fecha_Hora_Pago >= dia && pg.Fecha_Hora_Pago < siguienteDia);
            if (!string.IsNullOrEmpty(metodo)) delDia = delDia.Where(pg => pg.Metodo_Pago == metodo);
            ViewBag.Metodo = metodo;
            ViewBag.Metodos = FiltroReporteVM.MetodosPago;
            ViewBag.TotalDia = await delDia.Where(pg => pg.Estado == "Pagado").SumAsync(pg => (decimal?)pg.Monto) ?? 0;

            var query = delDia
                .Include(pg => pg.Pedido).ThenInclude(p => p.Mesa_Restaurante)
                .OrderByDescending(pg => pg.Fecha_Hora_Pago);

            var resultado = await query.ToPagedListAsync(page, pageSize);
            ViewBag.Page = resultado.Page;
            ViewBag.PageSize = resultado.PageSize;
            ViewBag.TotalPages = resultado.TotalPages;
            ViewBag.TotalCount = resultado.TotalCount;
            ViewBag.Fecha = dia;
            return View(resultado.Items);
        }

        [Authorize(Roles = "Cajero")]
        public async Task<IActionResult> Clientes(string? buscar, int page = 1, int pageSize = PaginationExtensions.DefaultPageSize)
        {
            buscar = FiltroReporteVM.TextoBusqueda(buscar);
            var query = _dbcontext.Clientes.AsQueryable();
            if (!string.IsNullOrWhiteSpace(buscar))
            {
                query = query.Where(c => c.Nombre.Contains(buscar) || c.Apellidos.Contains(buscar) || c.DNI.Contains(buscar) || c.Email.Contains(buscar));
            }
            var resultado = await query.OrderBy(c => c.Nombre).ToPagedListAsync(page, pageSize);
            ViewBag.Buscar = buscar;
            ViewBag.Page = resultado.Page;
            ViewBag.PageSize = resultado.PageSize;
            ViewBag.TotalPages = resultado.TotalPages;
            ViewBag.TotalCount = resultado.TotalCount;
            return View(resultado.Items);
        }

    }
}