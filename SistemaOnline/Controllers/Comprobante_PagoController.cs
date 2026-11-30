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
    public class Comprobante_PagoController : Controller
    {
        private readonly APPDBContext _context;
        public Comprobante_PagoController(APPDBContext context)
        {
            _context = context;
        }

        // Vista imprimible del comprobante (botón "Detalles" de Cajero/Facturacion):
        // reutiliza únicamente datos ya existentes (Comprobante_Pago + su Pedido), sin
        // inventar ningún dato de la empresa que el sistema no tenga registrado.
        [HttpGet]
        public async Task<IActionResult> Detalle(int id)
        {
            var comprobante = await _context.Comprobantes_Pagos
                .Include(c => c.Pedido).ThenInclude(p => p.Mesa_Restaurante)
                .Include(c => c.Pedido).ThenInclude(p => p.Empleado)
                .Include(c => c.Pedido).ThenInclude(p => p.Cliente)
                .Include(c => c.Pedido).ThenInclude(p => p.Pedido_Detalles).ThenInclude(pd => pd.Producto)
                .FirstOrDefaultAsync(c => c.ID_Comprobante == id);

            if (comprobante == null) return NotFound();

            return View(comprobante);
        }

        [HttpGet]
        public async Task<IActionResult> Lista(DateTime? desde, DateTime? hasta, string? tipo, string? metodo, string? estado, int page = 1, int pageSize = PaginationExtensions.DefaultPageSize)
        {
            var tiposComp = new List<string> { "Boleta", "Factura", "Sin comprobante" };
            var estadosComp = new List<string> { "Emitido", "Anulado" };
            tipo = FiltroReporteVM.Permitido(tipo, tiposComp);
            metodo = FiltroReporteVM.Permitido(metodo, FiltroReporteVM.MetodosPago);
            estado = FiltroReporteVM.Permitido(estado, estadosComp);
            var filtro = new FiltroReporteVM
            {
                Controlador = "Comprobante_Pago", Accion = nameof(Lista), Desde = desde, Hasta = hasta, Tipo = tipo, Metodo = metodo, Estado = estado,
                Tipos = tiposComp, Metodos = FiltroReporteVM.MetodosPago,
                Estados = estadosComp, EtiquetaTotal = "Total emitido"
            };
            var (ini, fin) = filtro.Rango();
            IQueryable<Comprobante_Pago> filtrados = _context.Comprobantes_Pagos;
            if (ini.HasValue) filtrados = filtrados.Where(c => c.Fecha_Emision >= ini);
            if (fin.HasValue) filtrados = filtrados.Where(c => c.Fecha_Emision < fin);
            if (tipo == "Sin comprobante") filtrados = filtrados.Where(c => c.Tipo_Comprobante == null);
            else if (!string.IsNullOrEmpty(tipo)) filtrados = filtrados.Where(c => c.Tipo_Comprobante == tipo);
            if (!string.IsNullOrEmpty(metodo)) filtrados = filtrados.Where(c => c.Metodo_Pago == metodo);
            if (!string.IsNullOrEmpty(estado)) filtrados = filtrados.Where(c => c.Estado_Comprobante == estado);
            filtro.Total = await filtrados.Where(c => c.Estado_Comprobante != "Anulado").SumAsync(c => (decimal?)c.Monto_Total) ?? 0;
            ViewBag.Filtro = filtro;

            var query = filtrados
                .Include(c => c.Pedido).ThenInclude(p => p.Mesa_Restaurante)
                .OrderByDescending(c => c.Fecha_Emision).ThenByDescending(c => c.ID_Comprobante);

            var resultado = await query.ToPagedListAsync(page, pageSize);
            var items = resultado.Items.Select(c => new Comprobante_PagoVM
            {
                ID_Comprobante = c.ID_Comprobante,
                Tipo_Comprobante = c.Tipo_Comprobante,
                Numero_Comprobante = c.Numero_Comprobante,
                Serie = c.Serie,
                Fecha_Emision = c.Fecha_Emision,
                Sub_Total = c.Sub_Total,
                Monto_Total = c.Monto_Total,
                IGV = c.IGV,
                Estado_Comprobante = c.Estado_Comprobante,
                Metodo_Pago = c.Metodo_Pago,
                Razon_Social = c.Razon_Social,
                RUC = c.RUC,
                Direccion_Fiscal = c.Direccion_Fiscal,
                ID_Pedido = c.ID_Pedido,
                PedidoInfo = PedidoResumen.Resumen(c.Pedido)
            }).ToList();

            ViewBag.Page = resultado.Page;
            ViewBag.PageSize = resultado.PageSize;
            ViewBag.TotalPages = resultado.TotalPages;
            ViewBag.TotalCount = resultado.TotalCount;
            return View(items);
        }

        [HttpGet]
        public async Task<IActionResult> Nuevo(int? idPedido)
        {
            if (!await _context.Pedidos.AnyAsync())
            {
                ViewData["Msg"] = "Debes registrar al menos un Pedido antes de registrar Comprobantes de Pago.";
                return View("~/Views/Negocio/Advertencia.cshtml");
            }

            var modelo = new Comprobante_PagoVM
            {
                Fecha_Emision = DateTime.Now,
                ID_Pedido = idPedido ?? 0,
                PedidosDisponibles = await ObtenerPedidos()
            };

            // Pre-poblar totales si viene de un pedido específico
            if (idPedido.HasValue)
            {
                var pedido = await _context.Pedidos.FindAsync(idPedido.Value);
                if (pedido != null)
                {
                    modelo.Sub_Total = pedido.SubTotal;
                    modelo.IGV = Math.Round(pedido.SubTotal * 0.18m, 2);
                    modelo.Monto_Total = pedido.Total;
                }
            }

            ViewBag.ResumenPedidos = await ObtenerResumenPedidos();
            return View(modelo);
        }

        // Monto desde el cual SUNAT exige identificar al comprador en una boleta.
        private const decimal MontoBoletaConDni = 700m;
        private const string ClientesVarios = "CLIENTES VARIOS";

        // Búsqueda del nombre por DNI (boleta) o RUC (factura) para el formulario de cobro.
        [HttpGet]
        public async Task<IActionResult> BuscarDocumento(string tipo, string numero, [FromServices] ConsultaDocumentoService consulta)
        {
            var r = await consulta.BuscarAsync(tipo, numero);
            return Json(new { encontrado = r.Encontrado, nombre = r.Nombre, direccion = r.Direccion, origen = r.Origen, mensaje = r.Mensaje });
        }

        // Siguiente número correlativo de la serie (B001 = boletas, F001 = facturas).
        private async Task<string> SiguienteNumero(string serie)
        {
            var numeros = await _context.Comprobantes_Pagos
                .Where(c => c.Serie == serie && c.Numero_Comprobante != null)
                .Select(c => c.Numero_Comprobante!)
                .ToListAsync();
            int max = numeros.Select(n => int.TryParse(n, out int v) ? v : 0).DefaultIfEmpty(0).Max();
            return (max + 1).ToString("D8");
        }

        // Valida los datos según el tipo de venta. Tres casos del día a día:
        //  - Venta rápida: el cliente paga y se va, sin boleta ni factura.
        //  - Boleta: DNI opcional (obligatorio desde S/ 700); sin DNI va a "CLIENTES VARIOS".
        //  - Factura: RUC, razón social y dirección fiscal obligatorios.
        private void ValidarDatosComprobante(Comprobante_PagoVM modelo, decimal totalPedido)
        {
            string[] camposFacturacion = { nameof(modelo.Tipo_Comprobante), nameof(modelo.Numero_Comprobante), nameof(modelo.Serie),
                nameof(modelo.Razon_Social), nameof(modelo.RUC), nameof(modelo.Direccion_Fiscal), nameof(modelo.DNI_Cliente) };
            // Serie y número los asigna el sistema: no se aceptan del formulario.
            ModelState.Remove(nameof(modelo.Numero_Comprobante));
            ModelState.Remove(nameof(modelo.Serie));
            modelo.Serie = null; modelo.Numero_Comprobante = null;

            if (!modelo.EmitirComprobante)
            {
                foreach (var campo in camposFacturacion) ModelState.Remove(campo);
                modelo.Tipo_Comprobante = null; modelo.Razon_Social = null; modelo.RUC = null;
                modelo.Direccion_Fiscal = null; modelo.DNI_Cliente = null;
                return;
            }

            modelo.Razon_Social = string.IsNullOrWhiteSpace(modelo.Razon_Social) ? null : modelo.Razon_Social.Trim();
            modelo.Direccion_Fiscal = string.IsNullOrWhiteSpace(modelo.Direccion_Fiscal) ? null : modelo.Direccion_Fiscal.Trim();
            if (modelo.Tipo_Comprobante == "Boleta")
            {
                ModelState.Remove(nameof(modelo.RUC)); modelo.RUC = null;
                modelo.DNI_Cliente = string.IsNullOrWhiteSpace(modelo.DNI_Cliente) ? null : modelo.DNI_Cliente.Trim();
                if (modelo.DNI_Cliente == null && Math.Max(modelo.Monto_Total, totalPedido) >= MontoBoletaConDni)
                    ModelState.AddModelError(nameof(modelo.DNI_Cliente), $"Para una boleta de S/ {MontoBoletaConDni:0} o más se debe identificar al cliente con su DNI.");
                if (modelo.DNI_Cliente != null && modelo.Razon_Social == null)
                    ModelState.AddModelError(nameof(modelo.Razon_Social), "Ingresa el nombre del cliente o búscalo por su DNI.");
                modelo.Razon_Social ??= ClientesVarios;
            }
            else if (modelo.Tipo_Comprobante == "Factura")
            {
                ModelState.Remove(nameof(modelo.DNI_Cliente)); modelo.DNI_Cliente = null;
                if (!ConsultaDocumentoService.RucValido(modelo.RUC))
                    ModelState.AddModelError(nameof(modelo.RUC), "Ingresa un RUC válido de 11 dígitos (empieza con 10, 15, 17 o 20).");
                if (modelo.Razon_Social == null)
                    ModelState.AddModelError(nameof(modelo.Razon_Social), "La razón social es obligatoria para una factura.");
                if (modelo.Direccion_Fiscal == null)
                    ModelState.AddModelError(nameof(modelo.Direccion_Fiscal), "La dirección fiscal es obligatoria para una factura.");
            }
            else
            {
                ModelState.AddModelError(nameof(modelo.Tipo_Comprobante), "Selecciona Boleta o Factura.");
            }
        }

        // Vincula el pedido con el cliente del comprobante (lo registra si es nuevo), para
        // que la próxima vez su DNI/RUC se encuentre directamente al cobrar.
        private async Task VincularCliente(Pedido pedido, Comprobante_PagoVM modelo)
        {
            string? dni = modelo.Tipo_Comprobante == "Boleta" ? modelo.DNI_Cliente : null;
            string? ruc = modelo.Tipo_Comprobante == "Factura" ? modelo.RUC : null;
            if (dni == null && ruc == null) return;

            var cliente = dni != null
                ? await _context.Clientes.FirstOrDefaultAsync(c => c.DNI == dni)
                : await _context.Clientes.FirstOrDefaultAsync(c => c.RUC == ruc);
            if (cliente == null)
            {
                string nombre = modelo.Razon_Social ?? "";
                string? apellidos = null;
                if (dni != null)
                {
                    // RENIEC devuelve "NOMBRES APELLIDO_PATERNO APELLIDO_MATERNO".
                    var partes = nombre.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (partes.Length >= 3) { apellidos = string.Join(" ", partes[^2..]); nombre = string.Join(" ", partes[..^2]); }
                }
                cliente = new Cliente
                {
                    Nombre = Recortar(nombre, 50),
                    Apellidos = Recortar(apellidos, 50),
                    DNI = dni,
                    RUC = ruc,
                    Direccion = Recortar(modelo.Direccion_Fiscal, 150)
                };
                await _context.Clientes.AddAsync(cliente);
                await _context.SaveChangesAsync();
            }
            pedido.ID_Cliente ??= cliente.ID_Cliente;
        }

        private static string? Recortar(string? texto, int max) =>
            string.IsNullOrWhiteSpace(texto) ? null : (texto.Length > max ? texto[..max] : texto);

        [HttpPost]
        public async Task<IActionResult> Nuevo(Comprobante_PagoVM modelo)
        {
            // Recarga el pedido desde la BD (nunca confiar en lo que llega del formulario)
            // para evitar que el mismo pedido se cobre dos veces: doble clic en "Guardar",
            // dos pestañas abiertas a la vez, o un idPedido manipulado en la URL.
            var pedidoACobrar = await _context.Pedidos.Include(p => p.Mesa_Restaurante)
                .FirstOrDefaultAsync(p => p.ID_Pedido == modelo.ID_Pedido);

            ValidarDatosComprobante(modelo, pedidoACobrar?.Total ?? 0);

            if (!Comprobante_PagoVM.MetodosPago.Any(m => m.Value == modelo.Metodo_Pago))
                ModelState.AddModelError(nameof(modelo.Metodo_Pago), "Selecciona un método de pago.");
            if (modelo.Fecha_Emision.HasValue && modelo.Fecha_Emision.Value.Date > DateTime.Today)
                ModelState.AddModelError(nameof(modelo.Fecha_Emision), "La fecha de emisión no puede ser futura.");

            if (pedidoACobrar == null)
            {
                ModelState.AddModelError(string.Empty, "El pedido seleccionado no existe.");
            }
            else if (pedidoACobrar.Estado_Pedido == "Pagado" ||
                await _context.Comprobantes_Pagos.AnyAsync(c => c.ID_Pedido == modelo.ID_Pedido && c.Estado_Comprobante != "Anulado"))
            {
                ModelState.AddModelError(string.Empty, "Este pedido ya fue cobrado anteriormente.");
            }
            else if (pedidoACobrar.Estado_Pedido != "Entregado")
            {
                ModelState.AddModelError(string.Empty, $"El pedido está «{pedidoACobrar.Estado_Pedido}»: solo se cobran pedidos entregados.");
            }
            else if (modelo.Monto_Total < pedidoACobrar.Total)
            {
                ModelState.AddModelError(nameof(modelo.Monto_Total), $"El monto total no puede ser menor al monto calculado del pedido ({pedidoACobrar.Total:C2}).");
            }

            if (!ModelState.IsValid)
            {
                modelo.PedidosDisponibles = await ObtenerPedidos();
                ViewBag.ResumenPedidos = await ObtenerResumenPedidos();
                return View(modelo);
            }

            // Montos siempre desde el pedido; el monto total puede incluir propina.
            modelo.Sub_Total = pedidoACobrar!.SubTotal;
            modelo.IGV = pedidoACobrar.Total - pedidoACobrar.SubTotal;
            if (modelo.EmitirComprobante)
            {
                modelo.Serie = modelo.Tipo_Comprobante == "Factura" ? "F001" : "B001";
                modelo.Numero_Comprobante = await SiguienteNumero(modelo.Serie);
            }

            var comprobante = new Comprobante_Pago
            {
                Tipo_Comprobante = modelo.EmitirComprobante ? modelo.Tipo_Comprobante : null,
                Numero_Comprobante = modelo.Numero_Comprobante,
                Serie = modelo.Serie,
                Fecha_Emision = modelo.Fecha_Emision ?? DateTime.Now,
                Sub_Total = modelo.Sub_Total,
                Monto_Total = modelo.Monto_Total,
                IGV = modelo.IGV,
                Estado_Comprobante = "Emitido",
                Metodo_Pago = modelo.Metodo_Pago,
                Razon_Social = modelo.Razon_Social,
                RUC = modelo.RUC,
                Direccion_Fiscal = modelo.Direccion_Fiscal,
                ID_Pedido = modelo.ID_Pedido
            };
            await _context.Comprobantes_Pagos.AddAsync(comprobante);

            // Crear registro en Pagos para que aparezca en el historial de pagos
            var pago = new Pago
            {
                Fecha_Hora_Pago = DateTime.Now,
                Monto           = modelo.Monto_Total,
                Metodo_Pago     = modelo.Metodo_Pago,
                Estado          = "Pagado",
                ID_Pedido       = modelo.ID_Pedido
            };
            await _context.Pagos.AddAsync(pago);

            await VincularCliente(pedidoACobrar, modelo);

            // Marcar pedido como Pagado y liberar la mesa si ya no tiene otro pedido activo
            pedidoACobrar.Estado_Pedido = "Pagado";
            await _context.SaveChangesAsync();
            await LiberarMesaSiCorresponde(pedidoACobrar.ID_Mesa);

            string documento = modelo.EmitirComprobante ? $"{modelo.Tipo_Comprobante} {modelo.Serie}-{modelo.Numero_Comprobante}" : "venta rápida sin comprobante";
            Services.NotificacionStore.Agregar("receipt_long", "Pago registrado", $"Pedido #{pedidoACobrar.ID_Pedido} cobrado por {modelo.Metodo_Pago} ({documento}).");
            AuditoriaStore.Registrar(User, "Registro de pago", "Pago",
                $"Se cobró el Pedido #{pago.ID_Pedido} por {pago.Monto:C2} ({pago.Metodo_Pago}), {documento}.");
            TempData["Exito"] = $"Pedido #{pedidoACobrar.ID_Pedido} cobrado: {documento}.";

            return modelo.EmitirComprobante
                ? RedirectToAction(nameof(Detalle), new { id = comprobante.ID_Comprobante })
                : RedirectToAction("Index", "Cajero");
        }

        private static readonly string[] EstadosPedidoActivo = { "Pendiente", "En Cocina", "Preparando", "Listo" };

        private async Task LiberarMesaSiCorresponde(int idMesa)
        {
            var mesa = await _context.Mesas.FindAsync(idMesa);
            if (mesa == null || mesa.Estado != "Ocupada") return;
            if (await _context.Pedidos.AnyAsync(p => p.ID_Mesa == idMesa && EstadosPedidoActivo.Contains(p.Estado_Pedido))) return;
            mesa.Estado = "Libre";
            await _context.SaveChangesAsync();
        }

        [HttpGet]
        public async Task<IActionResult> Editar(int id)
        {
            Comprobante_Pago? comprobante = await _context.Comprobantes_Pagos.FirstOrDefaultAsync(c => c.ID_Comprobante == id);
            if (comprobante == null) return NotFound();
            Comprobante_PagoVM modelo = new Comprobante_PagoVM
            {
                ID_Comprobante = comprobante.ID_Comprobante,
                Tipo_Comprobante = comprobante.Tipo_Comprobante,
                Numero_Comprobante = comprobante.Numero_Comprobante,
                Serie = comprobante.Serie,
                Fecha_Emision = comprobante.Fecha_Emision,
                Sub_Total = comprobante.Sub_Total,
                Monto_Total = comprobante.Monto_Total,
                IGV = comprobante.IGV,
                Estado_Comprobante = comprobante.Estado_Comprobante,
                Metodo_Pago = comprobante.Metodo_Pago,
                Razon_Social = comprobante.Razon_Social,
                RUC = comprobante.RUC,
                Direccion_Fiscal = comprobante.Direccion_Fiscal,
                ID_Pedido = comprobante.ID_Pedido,
                EmitirComprobante = comprobante.Tipo_Comprobante != null,
                PedidosDisponibles = await ObtenerPedidos(comprobante.ID_Pedido)
            };
            ViewBag.ResumenPedidos = await ObtenerResumenPedidos();
            return View(modelo);
        }

        [HttpPost]
        public async Task<IActionResult> Editar(Comprobante_PagoVM modelo)
        {
            var comprobante = await _context.Comprobantes_Pagos.Include(c => c.Pedido)
                .FirstOrDefaultAsync(c => c.ID_Comprobante == modelo.ID_Comprobante);
            if (comprobante == null) return NotFound();

            // Lo que identifica al comprobante no se edita: pedido, tipo, serie, número y montos
            // base. Antes, al no enviar el formulario "EmitirComprobante", se borraban la razón
            // social, el RUC y la dirección de cualquier boleta o factura que se editara.
            foreach (var campo in new[] { nameof(modelo.ID_Pedido), nameof(modelo.Tipo_Comprobante), nameof(modelo.Serie),
                         nameof(modelo.Numero_Comprobante), nameof(modelo.Sub_Total), nameof(modelo.IGV), nameof(modelo.DNI_Cliente) })
                ModelState.Remove(campo);
            modelo.ID_Pedido = comprobante.ID_Pedido;
            modelo.Tipo_Comprobante = comprobante.Tipo_Comprobante;
            modelo.Serie = comprobante.Serie;
            modelo.Numero_Comprobante = comprobante.Numero_Comprobante;
            modelo.Sub_Total = comprobante.Sub_Total;
            modelo.IGV = comprobante.IGV;
            modelo.Razon_Social = string.IsNullOrWhiteSpace(modelo.Razon_Social) ? null : modelo.Razon_Social.Trim();
            modelo.Direccion_Fiscal = string.IsNullOrWhiteSpace(modelo.Direccion_Fiscal) ? null : modelo.Direccion_Fiscal.Trim();

            if (comprobante.Tipo_Comprobante == "Factura")
            {
                if (!ConsultaDocumentoService.RucValido(modelo.RUC))
                    ModelState.AddModelError(nameof(modelo.RUC), "Ingresa un RUC válido de 11 dígitos.");
                if (modelo.Razon_Social == null)
                    ModelState.AddModelError(nameof(modelo.Razon_Social), "La razón social es obligatoria para una factura.");
                if (modelo.Direccion_Fiscal == null)
                    ModelState.AddModelError(nameof(modelo.Direccion_Fiscal), "La dirección fiscal es obligatoria para una factura.");
            }
            else
            {
                ModelState.Remove(nameof(modelo.RUC)); modelo.RUC = null;
                if (comprobante.Tipo_Comprobante == "Boleta") modelo.Razon_Social ??= ClientesVarios;
                else { modelo.Razon_Social = null; modelo.Direccion_Fiscal = null; }
            }
            if (!Comprobante_PagoVM.MetodosPago.Any(m => m.Value == modelo.Metodo_Pago))
                ModelState.AddModelError(nameof(modelo.Metodo_Pago), "Selecciona un método de pago.");
            if (modelo.Estado_Comprobante != "Emitido" && modelo.Estado_Comprobante != "Anulado")
                ModelState.AddModelError(nameof(modelo.Estado_Comprobante), "Selecciona un estado válido.");
            if (comprobante.Pedido != null && modelo.Monto_Total < comprobante.Pedido.Total)
                ModelState.AddModelError(nameof(modelo.Monto_Total), $"El monto total no puede ser menor al del pedido ({comprobante.Pedido.Total:C2}).");
            if (modelo.Fecha_Emision.HasValue && modelo.Fecha_Emision.Value.Date > DateTime.Today)
                ModelState.AddModelError(nameof(modelo.Fecha_Emision), "La fecha de emisión no puede ser futura.");
            bool reactivando = comprobante.Estado_Comprobante == "Anulado" && modelo.Estado_Comprobante == "Emitido";
            if (reactivando && (comprobante.Pedido?.Estado_Pedido == "Pagado" ||
                await _context.Comprobantes_Pagos.AnyAsync(c => c.ID_Pedido == comprobante.ID_Pedido && c.ID_Comprobante != comprobante.ID_Comprobante && c.Estado_Comprobante != "Anulado")))
                ModelState.AddModelError(nameof(modelo.Estado_Comprobante), "El pedido ya fue cobrado con otro comprobante; este no se puede volver a emitir.");

            if (!ModelState.IsValid)
            {
                modelo.PedidosDisponibles = await ObtenerPedidos(comprobante.ID_Pedido);
                ViewBag.ResumenPedidos = await ObtenerResumenPedidos();
                return View(modelo);
            }

            bool anulando = comprobante.Estado_Comprobante != "Anulado" && modelo.Estado_Comprobante == "Anulado";
            comprobante.Fecha_Emision = modelo.Fecha_Emision ?? comprobante.Fecha_Emision;
            comprobante.Monto_Total = modelo.Monto_Total;
            comprobante.Estado_Comprobante = modelo.Estado_Comprobante;
            comprobante.Metodo_Pago = modelo.Metodo_Pago;
            comprobante.Razon_Social = modelo.Razon_Social;
            comprobante.RUC = modelo.RUC;
            comprobante.Direccion_Fiscal = modelo.Direccion_Fiscal;

            // El pago registrado al cobrar debe reflejar el mismo método y monto, y si el
            // comprobante se anula, el pedido vuelve a quedar pendiente de cobro.
            var pagos = await _context.Pagos.Where(p => p.ID_Pedido == comprobante.ID_Pedido).ToListAsync();
            foreach (var pago in pagos)
            {
                pago.Metodo_Pago = modelo.Metodo_Pago;
                pago.Monto = modelo.Monto_Total;
                if (anulando) pago.Estado = "Anulado";
                if (reactivando) pago.Estado = "Pagado";
            }
            if (comprobante.Pedido != null)
            {
                if (anulando) comprobante.Pedido.Estado_Pedido = "Entregado";
                if (reactivando) comprobante.Pedido.Estado_Pedido = "Pagado";
            }
            await _context.SaveChangesAsync();
            if (anulando)
                AuditoriaStore.Registrar(User, "Anulación", "Comprobante",
                    $"Se anuló el comprobante #{comprobante.ID_Comprobante} del Pedido #{comprobante.ID_Pedido}; el pedido vuelve a estar por cobrar.");
            return RedirectToAction(nameof(Lista));
        }

        [HttpGet]
        public async Task<ActionResult> Eliminar(int id)
        {
            var comprobante = await _context.Comprobantes_Pagos.Include(c => c.Pedido).FirstOrDefaultAsync(c => c.ID_Comprobante == id);
            if (comprobante == null) return NotFound();
            // Borrar el comprobante sin más dejaba el pago registrado y el pedido como
            // "Pagado": ahora se revierte el cobro y el pedido vuelve a estar por cobrar.
            if (comprobante.Estado_Comprobante != "Anulado")
            {
                var pagos = await _context.Pagos.Where(p => p.ID_Pedido == comprobante.ID_Pedido).ToListAsync();
                _context.Pagos.RemoveRange(pagos);
                if (comprobante.Pedido != null && comprobante.Pedido.Estado_Pedido == "Pagado")
                    comprobante.Pedido.Estado_Pedido = "Entregado";
            }
            _context.Comprobantes_Pagos.Remove(comprobante);
            await _context.SaveChangesAsync();
            AuditoriaStore.Registrar(User, "Eliminación", "Comprobante",
                $"Se eliminó el comprobante #{id} del Pedido #{comprobante.ID_Pedido}.");
            return RedirectToAction(nameof(Lista));
        }

        private async Task<List<SelectListItem>> ObtenerPedidos(int incluirPedido = 0)
        {
            var pedidosYaCobrados = await _context.Comprobantes_Pagos
                .Where(c => c.Estado_Comprobante != "Anulado")
                .Select(c => c.ID_Pedido)
                .Distinct()
                .ToListAsync();

            var lista = await _context.Pedidos
                .Where(p => (p.Estado_Pedido == "Entregado" && !pedidosYaCobrados.Contains(p.ID_Pedido)) || p.ID_Pedido == incluirPedido)
                .Include(p => p.Mesa_Restaurante)
                .Select(p => new SelectListItem
                {
                    Value = p.ID_Pedido.ToString(),
                    Text = "Pedido #" + p.ID_Pedido + " — Mesa " + (p.Mesa_Restaurante != null ? p.Mesa_Restaurante.Numero_Mesa.ToString() : "?")
                }).ToListAsync();
            return lista;
        }

        private async Task<List<ResumenPedidoVM>> ObtenerResumenPedidos()
        {
            var pedidos = await _context.Pedidos
                .Include(p => p.Mesa_Restaurante)
                .Include(p => p.Pedido_Detalles)
                    .ThenInclude(pd => pd.Producto)
                .ToListAsync();

            return pedidos.Select(p => new ResumenPedidoVM
            {
                ID_Pedido = p.ID_Pedido,
                MesaNumero = p.Mesa_Restaurante != null ? p.Mesa_Restaurante.Numero_Mesa.ToString() : "-",
                SubTotal = p.SubTotal,
                Total = p.Total,
                Items = p.Pedido_Detalles.Select(pd => new ResumenItemVM
                {
                    Nombre = pd.Producto != null ? pd.Producto.Nombre_Plato : "-",
                    Cantidad = pd.Cantidad,
                    PrecioUnitario = pd.PrecioUnitario
                }).ToList()
            }).ToList();
        }
    }
}