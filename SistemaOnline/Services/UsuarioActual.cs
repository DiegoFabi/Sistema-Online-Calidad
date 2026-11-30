using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SistemaOnline.Data;
using SistemaOnline.Models;

namespace SistemaOnline.Services
{
    // Identifica al usuario autenticado por su ID (claim "idUser" que guarda el login),
    // no por su nombre de usuario: Nombre_Usuario no es único, así que buscar por nombre
    // podía devolver la cuenta de otra persona (p. ej. otro mesero con el mismo nombre).
    public static class UsuarioActual
    {
        public static int? IdUsuario(this ClaimsPrincipal usuario)
        {
            return int.TryParse(usuario.FindFirstValue("idUser"), out int id) ? id : null;
        }

        // Empleado vinculado a la cuenta con la que se inició sesión (null si no hay).
        public static async Task<Empleado?> EmpleadoActualAsync(this APPDBContext db, ClaimsPrincipal usuario)
        {
            int? id = usuario.IdUsuario();
            if (id == null) return null;
            return await db.Empleados.FirstOrDefaultAsync(e => e.ID_Usuario == id);
        }
    }
}
