namespace SistemaOnline.ViewModels
{
    // Datos del buscador de clientes reutilizable (_BuscadorCliente.cshtml).
    public class BuscadorClienteVM
    {
        public string IdBase { get; set; } = "cliente";   // prefijo único de los id del HTML
        public string Nombre { get; set; } = "ID_Cliente"; // name del campo oculto que se envía
        public int? Valor { get; set; }
        public string? Texto { get; set; }
        public bool Requerido { get; set; }
        public string Etiqueta { get; set; } = "Cliente";
        public string? Error { get; set; }
    }
}
