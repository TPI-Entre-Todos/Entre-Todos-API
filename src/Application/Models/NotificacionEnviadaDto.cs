using Domain.Entities;

namespace Application.Models
{
    // Historial del panel de Admin: notificaciones mandadas a mano, con quién la mandó y a quién.
    public class NotificacionEnviadaDto
    {
        public int Id { get; set; }
        public string Mensaje { get; set; } = string.Empty;
        public DateTime Fecha { get; set; } // UTC, sale con "Z"
        public bool Leida { get; set; }
        public int? ViajeId { get; set; }
        public string? ViajeNombre { get; set; }

        public int DestinatarioId { get; set; }
        public string DestinatarioNombre { get; set; } = string.Empty;
        public string DestinatarioEstado { get; set; } = string.Empty;

        public int? EnviadaPorId { get; set; }
        public string? EnviadaPorNombre { get; set; }

        public static NotificacionEnviadaDto Create(Notificacion n) => new()
        {
            Id = n.Id,
            Mensaje = n.Mensaje,
            Fecha = n.Fecha,
            Leida = n.Leida,
            ViajeId = n.ViajeId,
            ViajeNombre = n.Viaje?.Nombre,
            DestinatarioId = n.UsuarioId,
            DestinatarioNombre = n.Usuario?.Nombre ?? string.Empty,
            DestinatarioEstado = (n.Usuario?.Estado ?? Domain.Enums.EstadoUsuario.Activo).ToString(),
            EnviadaPorId = n.EnviadaPorId,
            EnviadaPorNombre = n.EnviadaPor?.Nombre,
        };

        public static List<NotificacionEnviadaDto> CreateList(List<Notificacion> lista) =>
            lista.Select(Create).ToList();
    }
}
