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
    public class EmpleadoController : Controller
    {
        private readonly APPDBContext _context;
        public EmpleadoController(APPDBContext context)
        {
            _context = context;
        }

        [HttpGet]
        public async Task<IActionResult> Lista(int page = 1, int pageSize = PaginationExtensions.DefaultPageSize)
        {
            var query = _context.Empleados
            .OrderBy(e => e.ID_Empleado)
            .Select(e => new EmpleadoVM
            {
                ID_Empleado = e.ID_Empleado,
                Nombre = e.Nombre,
                Apellidos = e.Apellidos,
                Direccion = e.Direccion,
                Cargo = e.Cargo,
                Telefono = e.Telefono,
                Estado = e.Estado,
                DNI = e.DNI,
                ID_Usuario = e.ID_Usuario,
                UsuarioNombre = e.Usuario != null ? e.Usuario.Nombre_Usuario : "-"
            });

            var resultado = await query.ToPagedListAsync(page, pageSize);

            var idsPagina = resultado.Items.Select(e => e.ID_Empleado).ToList();
            ViewBag.TurnosEmpleados = await _context.Empleados
                .Where(e => idsPagina.Contains(e.ID_Empleado))
                .Include(e => e.Empleado_Turnos)
                    .ThenInclude(et => et.Turno)
                .ToDictionaryAsync(
                    e => e.ID_Empleado,
                    e => e.Empleado_Turnos.FirstOrDefault()?.Turno?.Nombre_Turno ?? "Sin asignar"
                );

            ViewBag.Page = resultado.Page;
            ViewBag.PageSize = resultado.PageSize;
            ViewBag.TotalPages = resultado.TotalPages;
            ViewBag.TotalCount = resultado.TotalCount;
            return View(resultado.Items);
        }

        [HttpGet]
        public async Task<IActionResult> Nuevo()
        {
            var modelo = new EmpleadoVM
            {
                UsuariosDisponibles = await ObtenerUsuarios(),
                TurnosDisponibles = await _context.Turnos.Select(t => new SelectListItem
                {
                    Value = t.ID_Turno.ToString(),
                    Text = t.Nombre_Turno
                }).ToListAsync(),

                CargosDisponibles = await _context.Roles
                .Where(r => r.Nombre_Rol != "Cliente")
                .Select(r => new SelectListItem
                {
                    Value = r.Nombre_Rol,
                    Text = r.Nombre_Rol
                }).ToListAsync(),
            };
            return View(modelo);
        }


        // Reglas del empleado: DNI único, cargo existente y una cuenta de acceso coherente
        // (que exista, que tenga el mismo rol que el cargo y que no esté usada por otra persona).
        private async Task ValidarEmpleado(EmpleadoVM modelo)
        {
            if (await _context.Empleados.AnyAsync(e => e.DNI == modelo.DNI && e.ID_Empleado != modelo.ID_Empleado))
                ModelState.AddModelError(nameof(modelo.DNI), "Ya existe un empleado registrado con ese DNI.");
            if (!await _context.Roles.AnyAsync(r => r.Nombre_Rol == modelo.Cargo && r.Nombre_Rol != "Cliente"))
                ModelState.AddModelError(nameof(modelo.Cargo), "Selecciona un cargo válido.");
            if (modelo.ID_Turno.HasValue && !await _context.Turnos.AnyAsync(t => t.ID_Turno == modelo.ID_Turno))
                ModelState.AddModelError(nameof(modelo.ID_Turno), "Selecciona un turno válido.");
            if (modelo.ID_Usuario.HasValue)
            {
                var usuario = await _context.Usuarios.Include(u => u.Rol).FirstOrDefaultAsync(u => u.ID_Usuario == modelo.ID_Usuario);
                if (usuario == null)
                    ModelState.AddModelError(nameof(modelo.ID_Usuario), "Selecciona un usuario válido.");
                else if (usuario.Rol?.Nombre_Rol != modelo.Cargo)
                    ModelState.AddModelError(nameof(modelo.ID_Usuario), $"El usuario '{usuario.Nombre_Usuario}' tiene el rol {usuario.Rol?.Nombre_Rol}, que no coincide con el cargo {modelo.Cargo}.");
                else if (await _context.Empleados.AnyAsync(e => e.ID_Usuario == modelo.ID_Usuario && e.ID_Empleado != modelo.ID_Empleado)
                         || await _context.Clientes.AnyAsync(c => c.ID_Usuario == modelo.ID_Usuario))
                    ModelState.AddModelError(nameof(modelo.ID_Usuario), "Ese usuario ya está vinculado a otra persona.");
            }
        }

        [HttpPost]
        public async Task<IActionResult> Nuevo(EmpleadoVM modelo)
        {
            await ValidarEmpleado(modelo);
            if (modelo.Contrato_Fecha_Fin <= modelo.Contrato_Fecha_Inicio)
                ModelState.AddModelError(nameof(modelo.Contrato_Fecha_Fin), "La fecha de fin del contrato debe ser posterior a la fecha de inicio.");

            if (modelo.Contrato_Salario <= 100)
                ModelState.AddModelError(nameof(modelo.Contrato_Salario), "El salario debe ser mayor a 100.");

            if (string.IsNullOrWhiteSpace(modelo.Contrato_Tipo))
                ModelState.AddModelError(nameof(modelo.Contrato_Tipo), "El tipo de contrato es obligatorio.");

            if (string.IsNullOrWhiteSpace(modelo.Contrato_Clausula))
                ModelState.AddModelError(nameof(modelo.Contrato_Clausula), "La cláusula del contrato es obligatoria.");

            if (!ModelState.IsValid)
            {
                modelo.UsuariosDisponibles = await ObtenerUsuarios();
                modelo.TurnosDisponibles = await _context.Turnos.Select(t => new SelectListItem
                {
                    Value = t.ID_Turno.ToString(),
                    Text = t.Nombre_Turno
                }).ToListAsync();
                modelo.CargosDisponibles = await _context.Roles
                    .Where(r => r.Nombre_Rol != "Cliente")
                    .Select(r => new SelectListItem
                    {
                        Value = r.Nombre_Rol,
                        Text = r.Nombre_Rol
                    }).ToListAsync();
                return View(modelo);
            }

            Empleado empleado = new Empleado
            {
                Nombre = modelo.Nombre,
                Apellidos = modelo.Apellidos,
                Direccion = modelo.Direccion,
                Cargo = modelo.Cargo,
                Telefono = modelo.Telefono,
                Estado = modelo.Estado,
                DNI = modelo.DNI,
                ID_Usuario = modelo.ID_Usuario
            };

            await _context.Empleados.AddAsync(empleado);
            await _context.SaveChangesAsync();

            if (modelo.ID_Turno.HasValue)
            {
                Empleado_Turno relacion = new Empleado_Turno
                {
                    ID_Empleado = empleado.ID_Empleado,
                    ID_Turno = modelo.ID_Turno.Value
                };

                await _context.Empleados_Turnos.AddAsync(relacion);
            }

            // Contrato inicial del empleado, registrado en el mismo formulario
            // (los contratos posteriores se administran desde ContratoController).
            Contrato_Empleado contrato = new Contrato_Empleado
            {
                Fecha_Inicio = modelo.Contrato_Fecha_Inicio,
                Fecha_Fin = modelo.Contrato_Fecha_Fin,
                Tipo_Contrato = modelo.Contrato_Tipo,
                Salario = modelo.Contrato_Salario,
                Clausula = modelo.Contrato_Clausula,
                ID_Empleado = empleado.ID_Empleado
            };
            await _context.Contratos_Empleados.AddAsync(contrato);

            await _context.SaveChangesAsync();
            return RedirectToAction(nameof(Lista));
        }

        [HttpGet]
        public async Task<IActionResult> Editar(int id)
        {
            var empleado = await _context.Empleados
                    .Include(e => e.Empleado_Turnos)
                    .FirstOrDefaultAsync(e => e.ID_Empleado == id);

            if (empleado == null) return NotFound();

            EmpleadoVM modelo = new EmpleadoVM
            {
                ID_Empleado = empleado.ID_Empleado,
                Nombre = empleado.Nombre,
                Apellidos = empleado.Apellidos,
                Direccion = empleado.Direccion,
                Cargo = empleado.Cargo,
                Telefono = empleado.Telefono,
                Estado = empleado.Estado,
                DNI = empleado.DNI,
                ID_Usuario = empleado.ID_Usuario,

                UsuariosDisponibles = await ObtenerUsuarios(),

                TurnosDisponibles = await _context.Turnos.Select(t => new SelectListItem
                {
                    Value = t.ID_Turno.ToString(),
                    Text = t.Nombre_Turno
                }).ToListAsync(),

                CargosDisponibles = await _context.Roles
                .Where(r => r.Nombre_Rol != "Cliente")
                .Select(r => new SelectListItem
                {
                    Value = r.Nombre_Rol,
                    Text = r.Nombre_Rol
                }).ToListAsync(),

                ID_Turno = empleado.Empleado_Turnos.FirstOrDefault()?.ID_Turno
            };

            return View(modelo);
        }

        [HttpPost]
        public async Task<IActionResult> Editar(EmpleadoVM modelo)
        {
            await ValidarEmpleado(modelo);
            if (!ModelState.IsValid)
            {
                modelo.UsuariosDisponibles = await ObtenerUsuarios();
                modelo.TurnosDisponibles = await _context.Turnos.Select(t => new SelectListItem
                {
                    Value = t.ID_Turno.ToString(),
                    Text = t.Nombre_Turno
                }).ToListAsync();
                modelo.CargosDisponibles = await _context.Roles
                    .Where(r => r.Nombre_Rol != "Cliente")
                    .Select(r => new SelectListItem
                    {
                        Value = r.Nombre_Rol,
                        Text = r.Nombre_Rol
                    }).ToListAsync();
                return View(modelo);
            }

            var empleado = await _context.Empleados
                .Include(e => e.Empleado_Turnos)
                .FirstOrDefaultAsync(e => e.ID_Empleado == modelo.ID_Empleado);

            if (empleado == null) return NotFound();

            empleado.Nombre = modelo.Nombre;
            empleado.Apellidos = modelo.Apellidos;
            empleado.Direccion = modelo.Direccion;
            empleado.Cargo = modelo.Cargo;
            empleado.Telefono = modelo.Telefono;
            empleado.Estado = modelo.Estado;
            empleado.DNI = modelo.DNI;
            empleado.ID_Usuario = modelo.ID_Usuario;

            var turnoActual = empleado.Empleado_Turnos.FirstOrDefault();

            if (modelo.ID_Turno.HasValue)
            {
                if (turnoActual != null)
                {
                    if (turnoActual.ID_Turno != modelo.ID_Turno.Value)
                    {
                        _context.Empleados_Turnos.Remove(turnoActual);
                        _context.Empleados_Turnos.Add(new Empleado_Turno
                        {
                            ID_Empleado = empleado.ID_Empleado,
                            ID_Turno = modelo.ID_Turno.Value
                        });
                    }
                }
                else
                {
                    _context.Empleados_Turnos.Add(new Empleado_Turno
                    {
                        ID_Empleado = empleado.ID_Empleado,
                        ID_Turno = modelo.ID_Turno.Value
                    });
                }
            }
            else if (turnoActual != null)
            {
                _context.Empleados_Turnos.Remove(turnoActual);
            }

            await _context.SaveChangesAsync();
            return RedirectToAction(nameof(Lista));
        }

        [HttpGet]
        public async Task<ActionResult> Eliminar(int id)
        {
            if (await _context.Pedidos.AnyAsync(p => p.ID_Empleado == id))
            {
                TempData["Error"] = "No se puede eliminar un empleado que tiene pedidos asociados.";
                return RedirectToAction(nameof(Lista));
            }
            if (await _context.Contratos_Empleados.AnyAsync(c => c.ID_Empleado == id))
            {
                // No se elimina en cascada: a diferencia de un registro de inventario
                // auto-generado, el contrato es información de negocio (salario, cláusulas,
                // vigencia) que no debe perderse solo por borrar al empleado. Como Nuevo()
                // siempre crea un contrato inicial junto con el empleado, este bloqueo se
                // cumple para todo empleado — el mensaje indica a dónde ir para desbloquearlo.
                TempData["Error"] = "No se puede eliminar un empleado que tiene contratos asociados. Elimina primero sus contratos desde Gestión de Negocio → Contratos.";
                return RedirectToAction(nameof(Lista));
            }
            // El turno, a diferencia del contrato, no es información de negocio que deba
            // conservarse: es solo la asignación vigente del empleado a un horario. La FK
            // Empleados_Turnos -> Empleados no tiene ON DELETE CASCADE en el esquema real
            // (NO ACTION por defecto), así que hay que desvincularlo explícitamente aquí
            // antes de borrar al empleado, en vez de exigir que el administrador lo haga a mano.
            var turnosAsignados = await _context.Empleados_Turnos.Where(et => et.ID_Empleado == id).ToListAsync();
            _context.Empleados_Turnos.RemoveRange(turnosAsignados);

            Empleado empleado = await _context.Empleados.FirstAsync(e => e.ID_Empleado == id);
            _context.Empleados.Remove(empleado);
            await _context.SaveChangesAsync();
            return RedirectToAction(nameof(Lista));
        }

        private async Task<List<SelectListItem>> ObtenerUsuarios()
        {
            List<SelectListItem> lista = new List<SelectListItem>
            {
                new SelectListItem { Value = "", Text = "-- Ninguno --" }
            };
            lista.AddRange(await _context.Usuarios.Select(u => new SelectListItem
            {
                Value = u.ID_Usuario.ToString(),
                Text = u.Nombre_Usuario
            }).ToListAsync());
            return lista;
        }

        [HttpGet]
        public async Task<IActionResult> UsuariosPorCargo(string cargo, int idEmpleado = 0)
        {
            if (string.IsNullOrWhiteSpace(cargo))
                return Json(new List<object>());

            // Solo cuentas libres: las que ya usa otro empleado o un cliente no se ofrecen.
            var usuarios = await _context.Usuarios
                .Where(u => u.Rol.Nombre_Rol == cargo
                    && !_context.Empleados.Any(e => e.ID_Usuario == u.ID_Usuario && e.ID_Empleado != idEmpleado)
                    && !_context.Clientes.Any(c => c.ID_Usuario == u.ID_Usuario))
                .Select(u => new { value = u.ID_Usuario.ToString(), text = u.Nombre_Usuario })
                .ToListAsync();

            return Json(usuarios);
        }
    }
}