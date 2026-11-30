using System.Collections.Generic;
using System.Threading.Tasks;
using Application.Models;

namespace Application
{
    public interface INotificacionService
    {
        NotificacionDto CrearNotificacion(NotificacionCreateDto dto, int adminId);
        List<NotificacionDto> ObtenerPorUsuario(int usuarioId);
        List<NotificacionEnviadaDto> ObtenerEnviadas(int? adminId);
        void MarcarComoLeida(int id, int usuarioId);
    }
}
