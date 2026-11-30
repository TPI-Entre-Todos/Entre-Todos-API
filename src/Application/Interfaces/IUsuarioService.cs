
using Application.Models.Requests;
using Domain.Entities;
using Application.Models;
using Domain.Enums;
using System.Security.Claims;

namespace Application.Interfaces
{
    public interface IUsuarioService
    {
        List<UsuarioDto> GetAll();
        UsuarioDto GetById(int id);
        UsuarioDto Update(int id, UsuarioRequest request, int usuarioAutenticadoId, bool esAdmin);
        UsuarioDto CambiarRol(int id, Rol rol);
        Task<UsuarioDto> SuspenderAsync(int id, int usuarioAutenticadoId, CancellationToken cancellationToken = default);
        Task<UsuarioDto> ReactivarAsync(int id, CancellationToken cancellationToken = default);
        Task EliminarAsync(int id, int usuarioAutenticadoId, bool esAdmin, CancellationToken cancellationToken = default);

        /// <summary>
        /// Resuelve el usuario local a partir de un id token de Cognito ya validado.
        /// Si todavía no existe, lo crea (JIT provisioning).
        /// </summary>
        UsuarioDto GetOrCreateFromToken(ClaimsPrincipal principal);

        /// <summary>
        /// Reemplaza la foto de perfil. Un usuario sólo puede cambiar la propia, salvo que sea Admin.
        /// </summary>
        Task<UsuarioDto> ActualizarAvatarAsync(
            int id,
            Stream contenido,
            long tamanio,
            int usuarioAutenticadoId,
            bool esAdmin,
            CancellationToken cancellationToken = default);
    }
}
