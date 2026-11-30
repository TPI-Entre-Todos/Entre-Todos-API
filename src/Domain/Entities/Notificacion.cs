using System;

namespace Domain.Entities
{
    public class Notificacion
    {
        public int Id { get; set; }
        public int UsuarioId { get; set; } // A quién va dirigida
        public string Mensaje { get; set; }
        public DateTime Fecha { get; set; } // En UTC
        public bool Leida { get; set; }

        // Viaje al que se refiere, para que el front pueda llevar al usuario ahí.
        // Null si no tiene que ver con un viaje (o si el viaje se borró).
        public int? ViajeId { get; set; }

        // Admin que la mandó a mano desde el panel. Null si la generó el sistema
        // (gasto nuevo, pago cargado, etc.).
        public int? EnviadaPorId { get; set; }

        // Propiedades de navegación
        public Usuario? Usuario { get; set; }
        public Viaje? Viaje { get; set; }
        public Usuario? EnviadaPor { get; set; }

        public Notificacion(int usuarioId, string mensaje, int? viajeId = null, int? enviadaPorId = null)
        {
            UsuarioId = usuarioId;
            Mensaje = mensaje;
            ViajeId = viajeId;
            EnviadaPorId = enviadaPorId;
            Fecha = DateTime.UtcNow;
            Leida = false;
        }
    }
}
