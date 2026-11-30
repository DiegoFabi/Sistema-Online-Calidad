namespace SistemaOnline.ViewModels
{
    // Filtros comunes de los reportes de ventas, pagos y pedidos (rango de fechas,
    // método de pago, estado y tipo de comprobante). Cada listado usa solo los que necesita.
    public class FiltroReporteVM
    {
        public string Controlador { get; set; } = "";
        public string Accion { get; set; } = "Lista";
        public DateTime? Desde { get; set; }
        public DateTime? Hasta { get; set; }
        public string? Metodo { get; set; }
        public string? Estado { get; set; }
        public string? Tipo { get; set; }
        public List<string>? Metodos { get; set; }
        public List<string>? Estados { get; set; }
        public List<string>? Tipos { get; set; }
        // Total del periodo filtrado (p. ej. suma de pagos), si el listado lo muestra.
        public decimal? Total { get; set; }
        public string? EtiquetaTotal { get; set; }

        public bool HayFiltros => Desde.HasValue || Hasta.HasValue || !string.IsNullOrEmpty(Metodo) || !string.IsNullOrEmpty(Estado) || !string.IsNullOrEmpty(Tipo);

        // Límites para consultar: desde las 00:00 del día inicial hasta antes de las 00:00
        // del día siguiente al final (incluye todo el último día). Si vienen invertidas, se corrigen.
        public (DateTime? Inicio, DateTime? FinExclusivo) Rango()
        {
            DateTime? ini = Desde?.Date, fin = Hasta?.Date;
            if (ini.HasValue && fin.HasValue && fin < ini) (ini, fin) = (fin, ini);
            return (ini, fin?.AddDays(1));
        }

        // Devuelve la opción permitida que coincide con lo recibido (o null). Así ningún valor
        // escrito por el usuario en la URL se vuelve a mostrar en la página: se muestra la
        // constante de la lista (evita XSS reflejado, regla S5131 de SonarQube).
        public static string? Permitido(string? valor, IEnumerable<string>? opciones) =>
            valor == null || opciones == null ? null : opciones.FirstOrDefault(o => string.Equals(o, valor, StringComparison.Ordinal));

        // Texto libre de búsqueda: solo letras, números, espacios y . @ - _ (máx. 60).
        public static string? TextoBusqueda(string? valor)
        {
            if (string.IsNullOrWhiteSpace(valor)) return null;
            var limpio = new string(valor.Trim().Where(c => char.IsLetterOrDigit(c) || c == ' ' || c == '.' || c == '@' || c == '-' || c == '_').Take(60).ToArray());
            return limpio.Length == 0 ? null : limpio;
        }

        public static readonly List<string> MetodosPago = new() { "Efectivo", "Yape", "Plin", "Tarjeta" };
        public static readonly List<string> EstadosPedido = new() { "Pendiente", "En Cocina", "Preparando", "Listo", "Entregado", "Pagado", "Cancelado" };
    }
}
