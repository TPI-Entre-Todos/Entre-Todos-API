using System.ComponentModel.DataAnnotations;

namespace Application.Models.Requests
{
    // Registrar una transferencia del plan "Quedar a mano". Los ids son de ParticipanteViaje,
    // igual que en los pagos. El comprobante se sube después al primer tramo
    // (POST api/Pago/{id}/comprobante).
    public class LiquidacionRequest
    {
        public int RemitenteId { get; set; }
        public int DestinatarioId { get; set; }

        [Required]
        public decimal? Monto { get; set; }

        [Required]
        public string Metodo { get; set; } = string.Empty;
    }
}
