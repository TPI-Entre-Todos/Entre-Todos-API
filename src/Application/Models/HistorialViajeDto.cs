namespace Application.Models;

/// <summary>
/// Línea de tiempo de un viaje, armada con lo que ya queda guardado en la base
/// (viaje, invitaciones, gastos y pagos). Los eventos vienen del más viejo al más nuevo.
/// </summary>
public class HistorialViajeDto
{
    public int ViajeId { get; set; }
    public string Estado { get; set; } = "Activo";
    public List<EventoHistorialDto> Eventos { get; set; } = [];
}

public class EventoHistorialDto
{
    /// <summary>Uno de los valores de <see cref="TiposEventoHistorial"/>.</summary>
    public string Tipo { get; set; } = string.Empty;

    /// <summary>En UTC.</summary>
    public DateTime Fecha { get; set; }

    // Quién hizo la acción. El front lo compara con /api/Usuario/me para saber de qué lado va.
    public int? UsuarioId { get; set; }
    public string UsuarioNombre { get; set; } = string.Empty;

    // Sobre quién recae la acción: el invitado o quien recibe un pago.
    public int? DestinatarioUsuarioId { get; set; }
    public string? DestinatarioNombre { get; set; }

    // Datos del gasto o del pago, cuando corresponde.
    public string? Titulo { get; set; }
    public decimal? Monto { get; set; }
    public string? TipoDivision { get; set; }
    public string? Categoria { get; set; }
    public string? Metodo { get; set; }

    /// <summary>
    /// URL firmada del comprobante del gasto o del pago, o null si no tiene.
    /// Vence a los 15 minutos: si expira, se vuelve a pedir el historial.
    /// </summary>
    public string? ComprobanteUrl { get; set; }

    /// <summary>Id del gasto, pago o invitación de origen (para abrir el detalle).</summary>
    public int? ReferenciaId { get; set; }
}

public static class TiposEventoHistorial
{
    public const string ViajeCreado = "ViajeCreado";
    public const string InvitacionEnviada = "InvitacionEnviada";
    public const string InvitacionAceptada = "InvitacionAceptada";
    public const string InvitacionRechazada = "InvitacionRechazada";
    public const string GastoRegistrado = "GastoRegistrado";
    public const string PagoRegistrado = "PagoRegistrado";
}
