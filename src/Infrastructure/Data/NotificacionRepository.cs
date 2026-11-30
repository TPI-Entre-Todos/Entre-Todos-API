using Domain.Entities;
using Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Data
{
    public class NotificacionRepository : GenericRepository<Notificacion>, INotificacionRepository
    {
        public NotificacionRepository(ApplicationContext context) : base(context)
        {
        }

        public List<Notificacion> GetByUsuarioId(int usuarioId)
        {
            return _context.Notificaciones
                .Where(n => n.UsuarioId == usuarioId)
                .OrderByDescending(n => n.Fecha)
                .ToList();
        }

        public List<Notificacion> GetEnviadasPorAdmin(int? adminId)
        {
            var query = _context.Notificaciones
                .Include(n => n.Usuario)
                .Include(n => n.Viaje)
                .Include(n => n.EnviadaPor)
                .Where(n => n.EnviadaPorId != null);

            if (adminId.HasValue)
                query = query.Where(n => n.EnviadaPorId == adminId.Value);

            return query
                .OrderByDescending(n => n.Fecha)
                .ToList();
        }
    }
}
