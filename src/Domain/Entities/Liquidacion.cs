using System;
using System.Collections.Generic;

namespace Domain.Entities
{
    // Una transferencia del plan "Quedar a mano": el remitente le paga al destinatario aunque
    // entre ellos no haya una deuda directa. Se registra como uno o más Pagos (los tramos) que
    // siguen las deudas existentes, por ejemplo Sofia → Carlos y Carlos → Agustín para
    // "Sofia le paga a Agustín". Cada tramo es un Pago común, así que se revierte igual que
    // cualquier otro; esta entidad guarda la operación tal como la ve el usuario.
    public class Liquidacion
    {
        public int Id { get; set; }
        public int ViajeId { get; set; }

        public int RemitenteId { get; set; }    // El que transfiere
        public int DestinatarioId { get; set; } // El que recibe

        public decimal Monto { get; set; }
        public string Metodo { get; set; } = string.Empty;
        public DateTime Fecha { get; set; }

        public Viaje? Viaje { get; set; }
        public ParticipanteViaje? Remitente { get; set; }
        public ParticipanteViaje? Destinatario { get; set; }
        public ICollection<Pago> Tramos { get; set; } = [];

        public Liquidacion(int viajeId, int remitenteId, int destinatarioId, decimal monto, string metodo)
        {
            ViajeId = viajeId;
            RemitenteId = remitenteId;
            DestinatarioId = destinatarioId;
            Monto = monto;
            Metodo = metodo;
            Fecha = DateTime.UtcNow;
        }

        public Liquidacion() { }
    }
}
