using Domain.Entities;
namespace Application.Models
{
    public class NotificacionDto
    {
        public int Id { get; set; }
        public int UsuarioId { get; set; }
        public string Mensaje { get; set; }
        public DateTime Fecha { get; set; } // UTC, sale con "Z"
        public bool Leida { get; set; }
        public int? ViajeId { get; set; }

        // true si la mandó un Admin a mano; false si la generó el sistema.
        public bool EsDeAdmin { get; set; }

        public static NotificacionDto Create(Notificacion notificacion)
        {
            var dto = new NotificacionDto
            {
                Id = notificacion.Id,
                UsuarioId = notificacion.UsuarioId,
                Mensaje = notificacion.Mensaje,
                Fecha = notificacion.Fecha,
                Leida = notificacion.Leida,
                ViajeId = notificacion.ViajeId,
                EsDeAdmin = notificacion.EnviadaPorId.HasValue
            };
            return dto;
        }
        public static List<NotificacionDto> CreateList(List<Notificacion> notificaciones)
        {
            var dtos = new List<NotificacionDto>();
            foreach (var notificacion in notificaciones)
            {
                dtos.Add(Create(notificacion));
            }
            return dtos;
        }
    }
}
