using SistemaOnline.Data;
using SistemaOnline.Models;
using SistemaOnline.ViewModels;
using SistemaOnline.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace SistemaOnline.Controllers
{
    [Authorize(Roles = "Administrador,Mesero")]
    public class PedidoController : Controller
    {
        private readonly APPDBContext _context;
        private static readonly string[] EstadosMesaOcupada = { "Pendiente", "En Cocina", "Preparando", "Listo" };

        public PedidoController(APPDBContext context)
        {
            _context = context;
        }

        [HttpGet]
        public async Task<IActionResult> Lista(DateTime? desde, DateTime? hasta, string? estado, int page = 1, int pageSize = PaginationExtensions.DefaultPageSize)
        {
            estado = FiltroReporteVM.Permitido(estado, FiltroReporteVM.EstadosPedido);
            var filtro = new FiltroReporteVM
            {
                Controlador = "Pedido", Accion = nameof(Lista), Desde = desde, Hasta = hasta, Estado = estado,
                Estados = FiltroReporteVM.EstadosPedido, EtiquetaTotal = "Total de pedidos"
            };
            var (ini, fin) = filtro.Rango();
            IQueryable<Pedido> filtrados = _context.Pedidos;
            if (ini.HasValue) filtrados = filtrados.Where(p => p.Fecha >= ini);
            if (fin.HasValue) filtrados = filtrados.Where(p => p.Fecha < fin);
            if (!string.IsNullOrEmpty(estado)) filtrados = filtrados.Where(p => p.Estado_Pedido == estado);
            filtro.Total = await filtrados.Where(p => p.Estado_Pedido != "Cancelado").SumAsync(p => (decimal?)p.Total) ?? 0;
            ViewBag.Filtro = filtro;

            var query = filtrados
                .OrderByDescending(p => p.ID_Pedido)
                .Select(p => new PedidoVM
                {
                    ID_Pedido = p.ID_Pedido,
                    Fecha = p.Fecha,
                    Estado_Pedido = p.Estado_Pedido,
                    Observaciones = p.Observaciones,
                    ProductosResumen = p.Pedido_Detalles.Select(pd => pd.Producto.Nombre_Plato).ToList(),
                    SubTotal = p.SubTotal,
                    Total = p.Total,
                    ID_Empleado = p.ID_Empleado,
                    ID_Mesa = p.ID_Mesa,
                    ID_Cliente = p.ID_Cliente,
                    EmpleadoNombre = $"{p.Empleado.Nombre} {p.Empleado.Apellidos}",
                    MesaNumero = p.Mesa_Restaurante.Numero_Mesa.ToString(),
                    ClienteNombre = p.Cliente != null ? $"{p.Cliente.Nombre} {p.Cliente.Apellidos}" : null
                });

            var resultado = await query.ToPagedListAsync(page, pageSize);
            ViewBag.Page = resultado.Page;
            ViewBag.PageSize = resultado.PageSize;
            ViewBag.TotalPages = resultado.TotalPages;
            ViewBag.TotalCount = resultado.TotalCount;
            return View(resultado.Items);
        }

        [HttpGet]
        public async Task<IActionResult> Nuevo(int? mesaId = null)
        {
            if (!await _context.Empleados.AnyAsync() || !await _context.Mesas.AnyAsync())
            {
                if (User.IsInRole("Administrador"))
                {
                    ViewData["Msg"] = "Debes registrar al menos un Empleado y una Mesa antes de crear un Pedido.";
                    return View("~/Views/Negocio/Advertencia.cshtml");
                }
                return View("~/Views/Shared/SistemaNoConfigurado.cshtml");
            }

            bool esMesero = User.IsInRole("Mesero");
            int preselEmpleado = 0;
            List<SelectListItem> empleadosList;

            if (esMesero)
            {
                // Empleado vinculado a la cuenta del mesero (por ID de usuario, no por nombre)
                var empleado = await _context.EmpleadoActualAsync(User);
                preselEmpleado = empleado?.ID_Empleado ?? 0;
                empleadosList = empleado != null
                    ? new List<SelectListItem> { new SelectListItem { Value = empleado.ID_Empleado.ToString(), Text = $"{empleado.Nombre} {empleado.Apellidos}", Selected = true } }
                    : new List<SelectListItem>();
            }
            else
            {
                // Admin: show only Mesero-role employees
                empleadosList = await ObtenerEmpleadosMeseros();
            }

            PedidoVM modelo = new PedidoVM
            {
                Fecha = DateTime.Now,
                Estado_Pedido = "Pendiente",
                ID_Empleado = preselEmpleado,
                ID_Mesa = mesaId ?? 0,
                EmpleadosDisponibles = empleadosList,
                MesasDisponibles = await ObtenerMesas(),
                CategoriasProductos = await ObtenerCategoriasProductos()
            };
            ViewBag.MesasActivas = await ObtenerMesasConPedidoActivo();
            ViewBag.EsMesero = esMesero;
            return View(modelo);
        }

        [HttpPost]
        public async Task<IActionResult> Nuevo(PedidoVM modelo)
        {
            bool esMesero = User.IsInRole("Mesero");

            if (esMesero)
            {
                // El pedido siempre queda a nombre del mesero que inició sesión: se ignora
                // cualquier ID de empleado que llegue del formulario.
                var empleado = await _context.EmpleadoActualAsync(User);
                if (empleado == null)
                    ModelState.AddModelError(nameof(modelo.ID_Empleado), "Tu cuenta no está vinculada a un registro de empleado. Pide al administrador que la asocie.");
                else
                {
                    modelo.ID_Empleado = empleado.ID_Empleado;
                    ModelState.Remove(nameof(modelo.ID_Empleado));
                }
            }
            else if (!await _context.Empleados.AnyAsync(e => e.ID_Empleado == modelo.ID_Empleado && e.Cargo == "Mesero" && e.Estado == "Activo"))
            {
                ModelState.AddModelError(nameof(modelo.ID_Empleado), "Selecciona un mesero activo.");
            }
            // Un pedido nuevo siempre empieza en Pendiente; su avance lo hacen Cocina y Caja.
            modelo.Estado_Pedido = "Pendiente";
            ModelState.Remove(nameof(modelo.Estado_Pedido));

            if (!await _context.Mesas.AnyAsync(m => m.ID_Mesa == modelo.ID_Mesa))
                ModelState.AddModelError(nameof(modelo.ID_Mesa), "Selecciona una mesa válida.");
            else if (await _context.Pedidos.AnyAsync(p => p.ID_Mesa == modelo.ID_Mesa && EstadosMesaOcupada.Contains(p.Estado_Pedido)))
                ModelState.AddModelError(nameof(modelo.ID_Mesa), "La mesa seleccionada ya está ocupada por otro pedido activo.");

            if (modelo.ID_Cliente.HasValue && !await _context.Clientes.AnyAsync(c => c.ID_Cliente == modelo.ID_Cliente))
                ModelState.AddModelError(nameof(modelo.ID_Cliente), "Selecciona un cliente válido.");

            if (modelo.ProductosSeleccionados == null || !modelo.ProductosSeleccionados.Any())
                ModelState.AddModelError(nameof(modelo.ProductosSeleccionados), "Debes seleccionar al menos un producto.");
            else
                await ValidarProductosDisponibles(modelo.ProductosSeleccionados);

            Dictionary<int, decimal> ingredientesNecesarios = new();
            if (modelo.ProductosSeleccionados != null && modelo.ProductosSeleccionados.Any())
            {
                var (necesario, productosPorIngrediente) = await CalcularIngredientesNecesarios(modelo.ProductosSeleccionados, modelo.CantidadesProductos);
                ingredientesNecesarios = necesario;
                foreach (var error in await ValidarStockSuficiente(ingredientesNecesarios, productosPorIngrediente))
                {
                    ModelState.AddModelError(nameof(modelo.ProductosSeleccionados), error);
                }
            }

            if (!ModelState.IsValid)
            {
                modelo.EmpleadosDisponibles = esMesero ? new List<SelectListItem>() : await ObtenerEmpleadosMeseros();
                modelo.MesasDisponibles = await ObtenerMesas();
                modelo.ClienteNombre = await NombreCliente(modelo.ID_Cliente);
                modelo.CategoriasProductos = await ObtenerCategoriasProductos();
                ViewBag.MesasActivas = await ObtenerMesasConPedidoActivo();
                ViewBag.EsMesero = esMesero;
                return View(modelo);
            }

            // Recalcular totales desde productos seleccionados para evitar manipulación client-side
            decimal subTotalCalculado = 0;
            if (modelo.ProductosSeleccionados != null && modelo.ProductosSeleccionados.Any())
            {
                var precios = await _context.Productos
                    .Where(p => modelo.ProductosSeleccionados.Contains(p.ID_Producto))
                    .ToDictionaryAsync(p => p.ID_Producto, p => p.Precio);
                foreach (var idProd in modelo.ProductosSeleccionados)
                {
                    int qty = modelo.CantidadesProductos != null && modelo.CantidadesProductos.TryGetValue(idProd, out int q) && q > 0 ? q : 1;
                    if (precios.TryGetValue(idProd, out decimal precio)) subTotalCalculado += precio * qty;
                }
            }
            decimal igv = Math.Round(subTotalCalculado * 0.18m, 2);

            Pedido pedido = new Pedido
            {
                Fecha = DateTime.Now,
                Estado_Pedido = modelo.Estado_Pedido,
                Observaciones = modelo.Observaciones,
                SubTotal = subTotalCalculado,
                Total = subTotalCalculado + igv,
                ID_Empleado = modelo.ID_Empleado,
                ID_Mesa = modelo.ID_Mesa,
                ID_Cliente = modelo.ID_Cliente
            };
            await _context.Pedidos.AddAsync(pedido);
            await _context.SaveChangesAsync();

            // Marcar mesa como Ocupada
            var mesaParaOcupar = await _context.Mesas.FindAsync(pedido.ID_Mesa);
            if (mesaParaOcupar != null && mesaParaOcupar.Estado != "Ocupada")
            {
                mesaParaOcupar.Estado = "Ocupada";
                await _context.SaveChangesAsync();
            }

            if (User.IsInRole("Mesero"))
                Services.NotificacionStore.Agregar("restaurant_menu", "Nuevo pedido en cocina", $"Pedido #{pedido.ID_Pedido} enviado a cocina — Mesa {pedido.ID_Mesa}.");
            else
                Services.NotificacionStore.Agregar("receipt_long", "Pedido creado", $"Nuevo pedido #{pedido.ID_Pedido} registrado.");

            if (modelo.ProductosSeleccionados != null && modelo.ProductosSeleccionados.Any())
            {
                var productos = await _context.Productos
                    .Where(p => modelo.ProductosSeleccionados.Contains(p.ID_Producto))
                    .ToListAsync();

                foreach (var producto in productos)
                {
                    int cantidad = modelo.CantidadesProductos != null && modelo.CantidadesProductos.TryGetValue(producto.ID_Producto, out int qty) && qty > 0 ? qty : 1;
                    await _context.Pedidos_Detalles.AddAsync(new Pedido_Detalle
                    {
                        ID_Pedido = pedido.ID_Pedido,
                        ID_Producto = producto.ID_Producto,
                        Cantidad = cantidad,
                        PrecioUnitario = producto.Precio
                    });
                }

                // Descuenta del inventario los ingredientes consumidos por este pedido
                // (ya validado como suficiente mas arriba, antes de guardar).
                if (ingredientesNecesarios.Any())
                {
                    var inventariosAActualizar = await _context.Inventarios
                        .Where(i => ingredientesNecesarios.Keys.Contains(i.ID_Ingrediente))
                        .ToListAsync();
                    foreach (var inv in inventariosAActualizar)
                    {
                        if (ingredientesNecesarios.TryGetValue(inv.ID_Ingrediente, out decimal consumo))
                        {
                            inv.Cantidad_Stock -= consumo;
                        }
                    }
                }

                await _context.SaveChangesAsync();
            }

            TempData["Confetti"] = true;
            return RedirectToAction(nameof(Lista));
        }

        // Estados a los que se puede llevar un pedido desde el formulario de edición.
        // "Pagado" no se ofrece: un pedido solo queda pagado al cobrarlo en Caja
        // (Comprobante_Pago), que además registra el pago y emite el comprobante.
        private static readonly string[] EstadosEditables = { "Pendiente", "En Cocina", "Preparando", "Listo", "Entregado", "Cancelado" };
        private static readonly string[] EstadosCerrados = { "Pagado", "Cancelado" };

        private List<string> EstadosPermitidos(Pedido pedido)
        {
            // El mesero solo puede mantener su pedido en Pendiente o cancelarlo; el avance
            // en cocina y la entrega se registran desde los paneles de Cocina y Mesero.
            if (User.IsInRole("Mesero")) return new List<string> { "Pendiente", "Cancelado" };
            return EstadosEditables.ToList();
        }

        // Comprueba si el usuario actual puede editar/eliminar el pedido. Devuelve el
        // mensaje de error, o null si está permitido.
        private async Task<string?> RestriccionEdicion(Pedido pedido)
        {
            if (EstadosCerrados.Contains(pedido.Estado_Pedido))
                return $"El pedido #{pedido.ID_Pedido} está {pedido.Estado_Pedido.ToLower()} y ya no se puede modificar.";
            if (User.IsInRole("Mesero"))
            {
                var empleado = await _context.EmpleadoActualAsync(User);
                if (empleado == null || pedido.ID_Empleado != empleado.ID_Empleado)
                    return "Solo puedes modificar los pedidos que registraste tú.";
                if (pedido.Estado_Pedido != "Pendiente")
                    return "El pedido ya pasó a cocina; para cambiarlo, coordina con el chef o el administrador.";
            }
            return null;
        }

        [HttpGet]
        public async Task<IActionResult> Editar(int id)
        {
            Pedido? pedido = await _context.Pedidos
                .Include(p => p.Pedido_Detalles)
                .FirstOrDefaultAsync(p => p.ID_Pedido == id);
            if (pedido == null) return NotFound();
            string? restriccion = await RestriccionEdicion(pedido);
            if (restriccion != null)
            {
                TempData["Error"] = restriccion;
                return User.IsInRole("Mesero") ? RedirectToAction("Pedidos", "Mesero") : RedirectToAction(nameof(Lista));
            }
            PedidoVM modelo = new PedidoVM
            {
                ID_Pedido = pedido.ID_Pedido,
                Fecha = pedido.Fecha,
                Estado_Pedido = pedido.Estado_Pedido,
                Observaciones = pedido.Observaciones,
                SubTotal = pedido.SubTotal,
                Total = pedido.Total,
                ID_Empleado = pedido.ID_Empleado,
                ID_Mesa = pedido.ID_Mesa,
                ID_Cliente = pedido.ID_Cliente,
                ProductosSeleccionados = pedido.Pedido_Detalles?.Select(pd => pd.ID_Producto).ToList() ?? new List<int>(),
                CantidadesProductos = pedido.Pedido_Detalles?.GroupBy(pd => pd.ID_Producto).ToDictionary(g => g.Key, g => g.Sum(pd => pd.Cantidad)) ?? new Dictionary<int, int>(),
                EmpleadosDisponibles = await ObtenerEmpleadosParaEdicion(pedido.ID_Empleado),
                MesasDisponibles = await ObtenerMesas(pedido.ID_Pedido),
                ClienteNombre = await NombreCliente(pedido.ID_Cliente),
                CategoriasProductos = await ObtenerCategoriasProductos(pedido.Pedido_Detalles?.Select(pd => pd.ID_Producto))
            };
            ViewBag.EstadosPermitidos = EstadosPermitidos(pedido);
            return View(modelo);
        }

        [HttpPost]
        public async Task<IActionResult> Editar(PedidoVM modelo)
        {
            Pedido? pedido = await _context.Pedidos
                .Include(p => p.Pedido_Detalles)
                .FirstOrDefaultAsync(p => p.ID_Pedido == modelo.ID_Pedido);
            if (pedido == null) return NotFound();
            string? restriccion = await RestriccionEdicion(pedido);
            if (restriccion != null)
            {
                TempData["Error"] = restriccion;
                return User.IsInRole("Mesero") ? RedirectToAction("Pedidos", "Mesero") : RedirectToAction(nameof(Lista));
            }

            if (User.IsInRole("Mesero"))
            {
                // El mesero no puede reasignar el pedido a otro empleado.
                modelo.ID_Empleado = pedido.ID_Empleado;
                ModelState.Remove(nameof(modelo.ID_Empleado));
            }
            else if (modelo.ID_Empleado != pedido.ID_Empleado &&
                     !await _context.Empleados.AnyAsync(e => e.ID_Empleado == modelo.ID_Empleado && e.Cargo == "Mesero" && e.Estado == "Activo"))
            {
                ModelState.AddModelError(nameof(modelo.ID_Empleado), "Selecciona un mesero activo.");
            }

            if (!EstadosPermitidos(pedido).Contains(modelo.Estado_Pedido))
                ModelState.AddModelError(nameof(modelo.Estado_Pedido), "Selecciona un estado válido. Un pedido solo pasa a Pagado al cobrarlo en Caja.");

            if (!await _context.Mesas.AnyAsync(m => m.ID_Mesa == modelo.ID_Mesa))
                ModelState.AddModelError(nameof(modelo.ID_Mesa), "Selecciona una mesa válida.");
            else if (await _context.Pedidos.AnyAsync(p => p.ID_Mesa == modelo.ID_Mesa && p.ID_Pedido != modelo.ID_Pedido && EstadosMesaOcupada.Contains(p.Estado_Pedido)))
                ModelState.AddModelError(nameof(modelo.ID_Mesa), "La mesa seleccionada ya está ocupada por otro pedido activo.");

            if (modelo.ID_Cliente.HasValue && !await _context.Clientes.AnyAsync(c => c.ID_Cliente == modelo.ID_Cliente))
                ModelState.AddModelError(nameof(modelo.ID_Cliente), "Selecciona un cliente válido.");

            var productosPrevios = pedido.Pedido_Detalles?.Select(pd => pd.ID_Producto).ToList() ?? new List<int>();
            bool cancelando = modelo.Estado_Pedido == "Cancelado";
            if (!cancelando)
            {
                if (modelo.ProductosSeleccionados == null || !modelo.ProductosSeleccionados.Any())
                    ModelState.AddModelError(nameof(modelo.ProductosSeleccionados), "El pedido debe tener al menos un producto.");
                else
                    await ValidarProductosDisponibles(modelo.ProductosSeleccionados, productosPrevios);
            }

            // Ajuste de inventario: el stock ya se descontó al crear el pedido, así que solo
            // se valida y descuenta la diferencia entre la receta anterior y la nueva. Si se
            // cancela un pedido que aún no se empezó a preparar, se devuelve todo lo consumido.
            var cantidadesPrevias = pedido.Pedido_Detalles?.GroupBy(pd => pd.ID_Producto)
                .ToDictionary(g => g.Key, g => g.Sum(pd => pd.Cantidad)) ?? new Dictionary<int, int>();
            var (consumoPrevio, _) = await CalcularIngredientesNecesarios(productosPrevios, cantidadesPrevias);
            Dictionary<int, decimal> consumoNuevo = new();
            if (cancelando)
            {
                if (pedido.Estado_Pedido != "Pendiente") consumoNuevo = consumoPrevio; // ya se usaron
            }
            else if (modelo.ProductosSeleccionados != null && modelo.ProductosSeleccionados.Any())
            {
                var (necesario, productosPorIngrediente) = await CalcularIngredientesNecesarios(modelo.ProductosSeleccionados, modelo.CantidadesProductos);
                consumoNuevo = necesario;
                var adicional = necesario
                    .Select(kv => new { kv.Key, Extra = kv.Value - (consumoPrevio.TryGetValue(kv.Key, out var prev) ? prev : 0) })
                    .Where(x => x.Extra > 0)
                    .ToDictionary(x => x.Key, x => x.Extra);
                foreach (var error in await ValidarStockSuficiente(adicional, productosPorIngrediente))
                    ModelState.AddModelError(nameof(modelo.ProductosSeleccionados), error.Replace("registrar el pedido", "actualizar el pedido"));
            }

            if (!ModelState.IsValid)
            {
                modelo.EmpleadosDisponibles = await ObtenerEmpleadosParaEdicion(pedido.ID_Empleado);
                modelo.MesasDisponibles = await ObtenerMesas(modelo.ID_Pedido);
                modelo.ClienteNombre = await NombreCliente(modelo.ID_Cliente);
                modelo.CategoriasProductos = await ObtenerCategoriasProductos(productosPrevios);
                ViewBag.EstadosPermitidos = EstadosPermitidos(pedido);
                return View(modelo);
            }

            int mesaAnterior = pedido.ID_Mesa;
            pedido.Estado_Pedido = modelo.Estado_Pedido;
            pedido.Observaciones = modelo.Observaciones;
            pedido.ID_Empleado = modelo.ID_Empleado;
            pedido.ID_Mesa = modelo.ID_Mesa;
            pedido.ID_Cliente = modelo.ID_Cliente;

            if (!cancelando)
            {
                // Recalcular totales desde los precios de la BD (no se confía en el cliente)
                var productos = await _context.Productos
                    .Where(p => modelo.ProductosSeleccionados!.Contains(p.ID_Producto))
                    .ToListAsync();
                decimal subTotal = 0;
                if (pedido.Pedido_Detalles != null && pedido.Pedido_Detalles.Any())
                    _context.Pedidos_Detalles.RemoveRange(pedido.Pedido_Detalles);
                foreach (var producto in productos)
                {
                    int cantidad = modelo.CantidadesProductos != null && modelo.CantidadesProductos.TryGetValue(producto.ID_Producto, out int qty) && qty > 0 ? qty : 1;
                    subTotal += producto.Precio * cantidad;
                    await _context.Pedidos_Detalles.AddAsync(new Pedido_Detalle
                    {
                        ID_Pedido = pedido.ID_Pedido,
                        ID_Producto = producto.ID_Producto,
                        Cantidad = cantidad,
                        PrecioUnitario = producto.Precio
                    });
                }
                pedido.SubTotal = subTotal;
                pedido.Total = subTotal + Math.Round(subTotal * 0.18m, 2);
            }

            await AjustarInventario(consumoPrevio, consumoNuevo);
            await _context.SaveChangesAsync();

            // Sincroniza el estado de la(s) mesa(s): un pedido entregado o cancelado deja la
            // mesa libre, y si se reasignó a otra mesa también se libera la anterior.
            await SincronizarEstadoMesa(mesaAnterior);
            if (modelo.ID_Mesa != mesaAnterior)
            {
                await SincronizarEstadoMesa(modelo.ID_Mesa);
            }

            return User.IsInRole("Mesero") ? RedirectToAction("Pedidos", "Mesero") : RedirectToAction(nameof(Lista));
        }

        // Devuelve al inventario lo que ya no se consume y descuenta lo adicional.
        private async Task AjustarInventario(Dictionary<int, decimal> consumoPrevio, Dictionary<int, decimal> consumoNuevo)
        {
            var ingredientes = consumoPrevio.Keys.Union(consumoNuevo.Keys).ToList();
            if (!ingredientes.Any()) return;
            var inventarios = await _context.Inventarios.Where(i => ingredientes.Contains(i.ID_Ingrediente)).ToListAsync();
            foreach (var inv in inventarios)
            {
                decimal antes = consumoPrevio.TryGetValue(inv.ID_Ingrediente, out var a) ? a : 0;
                decimal ahora = consumoNuevo.TryGetValue(inv.ID_Ingrediente, out var b) ? b : 0;
                inv.Cantidad_Stock += antes - ahora;
            }
        }

        // Pone la mesa en "Ocupada" si todavia tiene algun pedido activo, o la libera
        // ("Libre") si no tiene ninguno. Usado tras editar un pedido, donde un cambio de
        // estado o de mesa puede dejar desactualizado el campo Estado de Mesa_Restaurante.
        private async Task SincronizarEstadoMesa(int idMesa)
        {
            bool tieneActivos = await _context.Pedidos
                .AnyAsync(p => p.ID_Mesa == idMesa && EstadosMesaOcupada.Contains(p.Estado_Pedido));
            var mesa = await _context.Mesas.FindAsync(idMesa);
            if (mesa == null) return;
            // Una mesa sin pedidos activos pero con una reserva vigente sigue Reservada.
            string nuevoEstado = tieneActivos ? "Ocupada"
                : mesa.Estado == "Reservada" ? "Reservada" : "Libre";
            if (mesa.Estado != nuevoEstado)
            {
                mesa.Estado = nuevoEstado;
                await _context.SaveChangesAsync();
            }
        }

        [HttpGet]
        public async Task<ActionResult> Eliminar(int id)
        {
            var tienePago = await _context.Pagos.AnyAsync(p => p.ID_Pedido == id);
            var tieneComprobante = await _context.Comprobantes_Pagos.AnyAsync(c => c.ID_Pedido == id);
            if (tienePago || tieneComprobante)
            {
                TempData["Error"] = "No se puede eliminar un pedido que tiene pagos o comprobantes asociados.";
                return RedirectToAction(nameof(Lista));
            }

            Pedido? pedido = await _context.Pedidos
                .Include(p => p.Pedido_Detalles)
                .Include(p => p.Mesa_Restaurante)
                .FirstOrDefaultAsync(p => p.ID_Pedido == id);
            if (pedido == null) return NotFound();
            if (User.IsInRole("Mesero"))
            {
                string? restriccion = await RestriccionEdicion(pedido);
                if (restriccion != null)
                {
                    TempData["Error"] = restriccion;
                    return RedirectToAction("Pedidos", "Mesero");
                }
            }

            // Un pedido que aún no se empezó a preparar devuelve al inventario los
            // ingredientes que se descontaron al registrarlo.
            if (pedido.Estado_Pedido == "Pendiente" && pedido.Pedido_Detalles != null && pedido.Pedido_Detalles.Any())
            {
                var cantidades = pedido.Pedido_Detalles.GroupBy(pd => pd.ID_Producto).ToDictionary(g => g.Key, g => g.Sum(pd => pd.Cantidad));
                var (consumo, _) = await CalcularIngredientesNecesarios(cantidades.Keys.ToList(), cantidades);
                await AjustarInventario(consumo, new Dictionary<int, decimal>());
            }

            // Se eliminan primero los detalles del pedido: sin esto, el DELETE del
            // pedido falla por la restricción de clave foránea de Pedido_Detalle
            // y el registro queda intacto en la base de datos.
            if (pedido.Pedido_Detalles != null && pedido.Pedido_Detalles.Any())
            {
                _context.Pedidos_Detalles.RemoveRange(pedido.Pedido_Detalles);
            }

            if (pedido.Mesa_Restaurante != null && pedido.Mesa_Restaurante.Estado == "Ocupada")
            {
                bool otroPedidoActivoEnMesa = await _context.Pedidos
                    .AnyAsync(p => p.ID_Mesa == pedido.ID_Mesa && p.ID_Pedido != pedido.ID_Pedido && EstadosMesaOcupada.Contains(p.Estado_Pedido));
                if (!otroPedidoActivoEnMesa)
                {
                    pedido.Mesa_Restaurante.Estado = "Libre";
                }
            }

            _context.Pedidos.Remove(pedido);
            await _context.SaveChangesAsync();
            return User.IsInRole("Mesero") ? RedirectToAction("Pedidos", "Mesero") : RedirectToAction(nameof(Lista));
        }

        private async Task<List<int>> ObtenerMesasConPedidoActivo()
        {
            // Usa la misma definicion de "mesa ocupada" que el resto del controlador
            // (EstadosMesaOcupada), para que este aviso no contradiga el estado real de la
            // mesa que ya se muestra en el Mapa de Mesas del Mesero. Antes consideraba
            // activo cualquier pedido que no fuera Pagado/Cancelado, lo que incluia estados
            // como "Entregado" que el resto del sistema ya trata como mesa libre.
            return await _context.Pedidos
                .Where(p => EstadosMesaOcupada.Contains(p.Estado_Pedido))
                .Select(p => p.ID_Mesa)
                .Distinct()
                .ToListAsync();
        }

        // Meseros activos, más el empleado que ya tiene asignado el pedido (aunque hoy esté
        // inactivo), para que la edición no lo reasigne sin querer.
        private async Task<List<SelectListItem>> ObtenerEmpleadosParaEdicion(int idEmpleadoActual)
        {
            return await _context.Empleados
                .Where(e => (e.Cargo == "Mesero" && e.Estado == "Activo") || e.ID_Empleado == idEmpleadoActual)
                .Select(e => new SelectListItem
                {
                    Value = e.ID_Empleado.ToString(),
                    Text = $"{e.Nombre} {e.Apellidos}"
                }).ToListAsync();
        }

        private async Task<List<SelectListItem>> ObtenerEmpleadosMeseros()
        {
            var lista = await _context.Empleados
                .Where(e => e.Cargo == "Mesero" && e.Estado == "Activo")
                .Select(e => new SelectListItem
                {
                    Value = e.ID_Empleado.ToString(),
                    Text = $"{e.Nombre} {e.Apellidos}"
                }).ToListAsync();
            return lista;
        }

        // pedidoActualId: al editar un pedido existente, su propia mesa no debe aparecer
        // deshabilitada solo porque ese mismo pedido la tiene activa.
        private async Task<List<SelectListItem>> ObtenerMesas(int? pedidoActualId = null)
        {
            var mesas = await _context.Mesas
                .OrderBy(m => m.Numero_Mesa)
                .ToListAsync();

            // IDs con pedidos activos: se muestran deshabilitadas para no poder seleccionarlas
            // (la validacion real, que no confia en el cliente, esta en Nuevo()/Editar() POST)
            var mesasOcupadas = await _context.Pedidos
                .Where(p => EstadosMesaOcupada.Contains(p.Estado_Pedido) && p.ID_Pedido != pedidoActualId)
                .Select(p => p.ID_Mesa)
                .Distinct()
                .ToListAsync();
            var ocupadasSet = new HashSet<int>(mesasOcupadas);

            return mesas.Select(m => new SelectListItem
            {
                Value = m.ID_Mesa.ToString(),
                Text = ocupadasSet.Contains(m.ID_Mesa)
                    ? $"Mesa {m.Numero_Mesa} ({m.Ubicacion}) — Ocupada"
                    : $"Mesa {m.Numero_Mesa} ({m.Ubicacion})",
                Disabled = ocupadasSet.Contains(m.ID_Mesa)
            }).ToList();
        }

        // Nombre del cliente elegido, para mostrarlo en el buscador al editar o al volver
        // con errores (el formulario ya no carga la lista completa de clientes).
        private async Task<string?> NombreCliente(int? idCliente)
        {
            if (idCliente is not > 0) return null;
            return await _context.Clientes.Where(c => c.ID_Cliente == idCliente)
                .Select(c => ((c.Nombre ?? "") + " " + (c.Apellidos ?? "")).Trim()).FirstOrDefaultAsync();
        }

        private async Task<List<CategoriaProductosVM>> ObtenerCategoriasProductos(IEnumerable<int>? incluirSiempre = null)
        {
            var categorias = await _context.Productos_Categorias
                .Include(c => c.Productos)
                .ToListAsync();

            return categorias.Select(c => new CategoriaProductosVM
            {
                ID_Categoria = c.ID_Categoria,
                Nombre_Categoria = c.Nombre_Categoria,
                Productos = (c.Productos ?? new List<Producto>())
                    .Where(p => p.Disponibilidad || (incluirSiempre != null && incluirSiempre.Contains(p.ID_Producto)))
                    .Select(p => new ProductoOpcionVM
                    {
                        ID_Producto = p.ID_Producto,
                        Nombre_Plato = p.Nombre_Plato,
                        Precio = p.Precio
                    }).ToList()
            }).ToList();
        }

        // Rechaza productos inexistentes o marcados como no disponibles (p. ej. agotados),
        // ya que el formulario podría enviarlos aunque no aparezcan en la carta.
        private async Task ValidarProductosDisponibles(List<int> productos, IEnumerable<int>? yaEnElPedido = null)
        {
            var ids = productos.Distinct().ToList();
            var existentes = await _context.Productos.Where(p => ids.Contains(p.ID_Producto))
                .Select(p => new { p.ID_Producto, p.Nombre_Plato, p.Disponibilidad }).ToListAsync();
            if (existentes.Count != ids.Count)
                ModelState.AddModelError(nameof(PedidoVM.ProductosSeleccionados), "Uno o más productos seleccionados no existen.");
            var previos = new HashSet<int>(yaEnElPedido ?? Enumerable.Empty<int>());
            foreach (var p in existentes.Where(p => !p.Disponibilidad && !previos.Contains(p.ID_Producto)))
                ModelState.AddModelError(nameof(PedidoVM.ProductosSeleccionados), $"El producto '{p.Nombre_Plato}' no está disponible en este momento.");
        }

        // Suma, por ingrediente, cuanto se necesita para preparar los productos seleccionados
        // (receta de Producto_Ingrediente x cantidad pedida), y de que producto(s) viene cada
        // ingrediente (para poder decir en el mensaje de error que producto es el responsable).
        // Productos sin receta (ej. bebidas) simplemente no aportan ninguna restriccion de stock.
        private async Task<(Dictionary<int, decimal> Necesario, Dictionary<int, List<string>> ProductosPorIngrediente)> CalcularIngredientesNecesarios(List<int> productosSeleccionados, Dictionary<int, int>? cantidadesProductos)
        {
            var cantidadPorProducto = new Dictionary<int, int>();
            foreach (var idProd in productosSeleccionados)
            {
                int qty = cantidadesProductos != null && cantidadesProductos.TryGetValue(idProd, out int q) && q > 0 ? q : 1;
                cantidadPorProducto[idProd] = cantidadPorProducto.TryGetValue(idProd, out int actual) ? actual + qty : qty;
            }

            var recetas = await _context.Productos_Ingredientes
                .Include(pi => pi.Producto)
                .Where(pi => cantidadPorProducto.Keys.Contains(pi.ID_Producto))
                .ToListAsync();

            var necesarioPorIngrediente = new Dictionary<int, decimal>();
            var productosPorIngrediente = new Dictionary<int, List<string>>();
            foreach (var receta in recetas)
            {
                decimal necesario = receta.Cantidad * cantidadPorProducto[receta.ID_Producto];
                necesarioPorIngrediente[receta.ID_Ingrediente] = necesarioPorIngrediente.TryGetValue(receta.ID_Ingrediente, out decimal actual)
                    ? actual + necesario
                    : necesario;

                if (!productosPorIngrediente.TryGetValue(receta.ID_Ingrediente, out var nombres))
                {
                    nombres = new List<string>();
                    productosPorIngrediente[receta.ID_Ingrediente] = nombres;
                }
                string nombreProducto = receta.Producto?.Nombre_Plato ?? $"producto #{receta.ID_Producto}";
                if (!nombres.Contains(nombreProducto)) nombres.Add(nombreProducto);
            }
            return (necesarioPorIngrediente, productosPorIngrediente);
        }

        // Compara lo necesario contra el stock disponible y devuelve un mensaje claro por cada
        // ingrediente insuficiente, indicando el ingrediente, el o los productos que lo requieren,
        // y el stock disponible vs. el necesario (lista vacia = hay stock para todo el pedido).
        private async Task<List<string>> ValidarStockSuficiente(Dictionary<int, decimal> necesarioPorIngrediente, Dictionary<int, List<string>> productosPorIngrediente)
        {
            var errores = new List<string>();
            if (!necesarioPorIngrediente.Any())
            {
                return errores;
            }

            var inventarios = await _context.Inventarios
                .Include(i => i.Ingrediente)
                .Where(i => necesarioPorIngrediente.Keys.Contains(i.ID_Ingrediente))
                .ToListAsync();

            foreach (var (idIngrediente, cantidadNecesaria) in necesarioPorIngrediente)
            {
                var inv = inventarios.FirstOrDefault(i => i.ID_Ingrediente == idIngrediente);
                decimal disponible = inv?.Cantidad_Stock ?? 0;
                if (disponible < cantidadNecesaria)
                {
                    string nombre = inv?.Ingrediente?.Nombre_Ingrediente ?? $"ingrediente #{idIngrediente}";
                    string unidad = inv?.Ingrediente?.Unidad_Medida ?? "";
                    string productos = productosPorIngrediente.TryGetValue(idIngrediente, out var lista) && lista.Any()
                        ? string.Join(", ", lista)
                        : "el producto seleccionado";
                    errores.Add($"No se pudo registrar el pedido: falta stock de '{nombre}' para {productos} " +
                                 $"(disponible: {disponible:0.###} {unidad}, necesario: {cantidadNecesaria:0.###} {unidad}).");
                }
            }
            return errores;
        }
    }
}