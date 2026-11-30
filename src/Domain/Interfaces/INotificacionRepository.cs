using System.Collections.Generic;
using System.Threading.Tasks;
using Domain.Entities;

namespace Domain.Interfaces
{
    public interface INotificacionRepository : IGenericRepository<Notificacion>
    {
        List<Notificacion> GetByUsuarioId(int usuarioId);

        // Las mandadas a mano por un Admin (todas o sólo las de uno), de la más nueva a la más vieja.
        List<Notificacion> GetEnviadasPorAdmin(int? adminId);
    }
}
