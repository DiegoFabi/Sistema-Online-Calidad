using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SistemaOnline.Data;

namespace SistemaOnline.Services
{
    // Resultado de buscar a una persona (DNI) o empresa (RUC) para el comprobante.
    public record ResultadoDocumento(bool Encontrado, string? Nombre, string? Direccion, string Origen, string? Mensaje = null);

    // Busca el nombre asociado a un DNI o RUC para completar la boleta o factura:
    //  1. Primero entre los clientes ya registrados (no requiere internet).
    //  2. Si no está y se configuró un token, consulta API Perú (apiperu.pe):
    //     POST https://apiperu.pe/api/dni  {"dni":"12345678"}
    //     POST https://apiperu.pe/api/ruc  {"ruc":"20123456789"}
    //     con el encabezado Authorization: Bearer <token>.
    // Configuración (appsettings o variables de entorno; en Railway con "__" en vez de ":"):
    //   ConsultaDocumentos:Token   -> token de apiperu.pe (si falta, solo se usa la BD local)
    //   ConsultaDocumentos:UrlDni  -> por defecto https://apiperu.pe/api/dni
    //   ConsultaDocumentos:UrlRuc  -> por defecto https://apiperu.pe/api/ruc
    //   Si una URL contiene {0} (p. ej. .../dni/{0}), se consulta por GET con el número en
    //   la ruta, para poder cambiar de proveedor sin tocar el código.
    public class ConsultaDocumentoService
    {
        private readonly APPDBContext _db;
        private readonly IHttpClientFactory _http;
        private readonly IConfiguration _config;
        private readonly ILogger<ConsultaDocumentoService> _log;

        public ConsultaDocumentoService(APPDBContext db, IHttpClientFactory http, IConfiguration config, ILogger<ConsultaDocumentoService> log)
        {
            _db = db; _http = http; _config = config; _log = log;
        }

        public static bool DniValido(string? dni) => dni != null && dni.Length == 8 && dni.All(char.IsDigit);
        public static bool RucValido(string? ruc) => ruc != null && ruc.Length == 11 && ruc.All(char.IsDigit) && (ruc.StartsWith("10") || ruc.StartsWith("15") || ruc.StartsWith("17") || ruc.StartsWith("20"));

        public async Task<ResultadoDocumento> BuscarAsync(string tipo, string numero)
        {
            numero = (numero ?? "").Trim();
            bool esDni = string.Equals(tipo, "dni", StringComparison.OrdinalIgnoreCase);
            if (esDni ? !DniValido(numero) : !RucValido(numero))
                return new ResultadoDocumento(false, null, null, "validacion", esDni ? "El DNI debe tener 8 dígitos." : "El RUC debe tener 11 dígitos y empezar con 10, 15, 17 o 20.");

            var cliente = esDni
                ? await _db.Clientes.AsNoTracking().FirstOrDefaultAsync(c => c.DNI == numero)
                : await _db.Clientes.AsNoTracking().FirstOrDefaultAsync(c => c.RUC == numero);
            if (cliente != null)
            {
                string nombre = $"{cliente.Nombre} {cliente.Apellidos}".Trim();
                return new ResultadoDocumento(true, nombre, cliente.Direccion, "clientes");
            }

            string? token = _config["ConsultaDocumentos:Token"];
            if (string.IsNullOrWhiteSpace(token))
                return new ResultadoDocumento(false, null, null, "clientes", "No está registrado como cliente. Escribe el nombre manualmente.");

            string url = esDni
                ? _config["ConsultaDocumentos:UrlDni"] ?? "https://apiperu.pe/api/dni"
                : _config["ConsultaDocumentos:UrlRuc"] ?? "https://apiperu.pe/api/ruc";
            try
            {
                var cliente_http = _http.CreateClient();
                cliente_http.Timeout = TimeSpan.FromSeconds(6);
                using var req = url.Contains("{0}")
                    ? new HttpRequestMessage(HttpMethod.Get, string.Format(url, numero))
                    : new HttpRequestMessage(HttpMethod.Post, url)
                    {
                        // Cuerpo con longitud fija (no "chunked"): algunos servidores no leen el JSON si no
                        // reciben Content-Length.
                        Content = new StringContent(JsonSerializer.Serialize(new Dictionary<string, string> { [esDni ? "dni" : "ruc"] = numero }),
                            System.Text.Encoding.UTF8, "application/json")
                    };
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                using var resp = await cliente_http.SendAsync(req);
                if (!resp.IsSuccessStatusCode)
                    return new ResultadoDocumento(false, null, null, "externo", "No se encontró el documento en el servicio de consulta.");
                using var json = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                var raiz = json.RootElement;
                if (raiz.ValueKind == JsonValueKind.Object && raiz.TryGetProperty("success", out var exito) && exito.ValueKind == JsonValueKind.False)
                    return new ResultadoDocumento(false, null, null, "externo", esDni ? "No se encontró el DNI." : "No se encontró el RUC.");
                foreach (var envoltura in new[] { "data", "result", "resultado", "datos" })
                    if (raiz.ValueKind == JsonValueKind.Object && raiz.TryGetProperty(envoltura, out var interno) && interno.ValueKind == JsonValueKind.Object)
                    { raiz = interno; break; }
                string? Leer(params string[] claves)
                {
                    foreach (var k in claves)
                        if (raiz.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()))
                            return v.GetString()!.Trim();
                    return null;
                }
                if (esDni)
                {
                    string? completo = Leer("nombreCompleto", "nombre_completo", "nombres_completos", "full_name");
                    if (completo == null)
                    {
                        var partes = new[] { Leer("nombres", "first_name"), Leer("apellidoPaterno", "apellido_paterno", "ap_paterno", "first_last_name"), Leer("apellidoMaterno", "apellido_materno", "ap_materno", "second_last_name") };
                        completo = string.Join(" ", partes.Where(p => !string.IsNullOrWhiteSpace(p)));
                    }
                    return string.IsNullOrWhiteSpace(completo)
                        ? new ResultadoDocumento(false, null, null, "externo", "No se encontró el DNI.")
                        : new ResultadoDocumento(true, completo, null, "externo");
                }
                string? razon = Leer("nombre_o_razon_social", "razonSocial", "razon_social", "nombre");
                return razon == null
                    ? new ResultadoDocumento(false, null, null, "externo", "No se encontró el RUC.")
                    : new ResultadoDocumento(true, razon, Leer("direccion_completa", "direccion"), "externo");
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException || ex is JsonException)
            {
                _log.LogWarning(ex, "Fallo la consulta externa del documento {Tipo}", tipo);
                return new ResultadoDocumento(false, null, null, "externo", "El servicio de consulta no respondió. Escribe el nombre manualmente.");
            }
        }
    }
}
