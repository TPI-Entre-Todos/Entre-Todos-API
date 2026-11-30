
using Domain.Entities;
using Domain.Exceptions;
using Domain.Interfaces;
using Application.Interfaces;
using Application.Models.Requests;
using Application.Models;
using Domain.Enums;
using System.Security.Claims;

namespace Application.Services
{
    public class UsuarioService : IUsuarioService
    {
        private const string ContenedorAvatares = "avatars";

        private readonly IUsuarioRepository _usuarioRepository;
        private readonly IParticipanteViajeRepository _participanteViajeRepository;
        private readonly IFileStorageService _fileStorageService;
        private readonly IIdentityProviderService _identityProvider;

        public UsuarioService(
            IUsuarioRepository usuarioRepository,
            IParticipanteViajeRepository participanteViajeRepository,
            IFileStorageService fileStorageService,
            IIdentityProviderService identityProvider)
        {
            _usuarioRepository = usuarioRepository;
            _participanteViajeRepository = participanteViajeRepository;
            _fileStorageService = fileStorageService;
            _identityProvider = identityProvider;
        }

        public List<UsuarioDto> GetAll()
        {
            var usuarios = _usuarioRepository.GetAll();
            return UsuarioDto.CreateList(usuarios);
        }

        public UsuarioDto GetById(int id)
        {
            if (id <= 0)
                throw new BadRequestException("Id de usuario inválido.");

            var usuario = _usuarioRepository.GetById(id);
            if (usuario == null)
                throw new NotFoundException("Usuario no encontrado.");

            return UsuarioDto.Create(usuario);
        }

        /// <summary>
        /// El email y la contraseña los administra Cognito: acá sólo se edita el nombre.
        /// Un usuario únicamente puede editarse a sí mismo, salvo que sea Admin.
        /// </summary>
        public UsuarioDto Update(int id, UsuarioRequest request, int usuarioAutenticadoId, bool esAdmin)
        {
            if (id <= 0)
                throw new BadRequestException("Id de usuario inválido.");

            if (request == null)
                throw new BadRequestException("Solicitud de actualización inválida.");

            if (!esAdmin && id != usuarioAutenticadoId)
                throw new Domain.Exceptions.UnauthorizedAccessException("Sólo podés editar tu propio perfil.");

            var existing = _usuarioRepository.GetById(id);
            if (existing == null)
                throw new NotFoundException("Usuario no encontrado.");

            if (string.IsNullOrWhiteSpace(request.Nombre))
                throw new BadRequestException("El nombre es obligatorio.");

            existing.Nombre = request.Nombre.Trim();

            return UsuarioDto.Create(_usuarioRepository.Update(existing));
        }

        public UsuarioDto CambiarRol(int id, Rol rol)
        {
            Usuario? existing = _usuarioRepository.GetById(id);
            if (existing == null)
                throw new NotFoundException("Usuario no encontrado.");

            if (!Enum.IsDefined(rol))
                throw new BadRequestException("Rol inválido. Los roles válidos son: User (0), Admin (1).");

            if (existing.Rol == rol)
                throw new BadRequestException($"El usuario ya tiene asignado el rol {rol}.");

            if (existing.Estado == EstadoUsuario.Eliminado)
                throw new BadRequestException("No se puede cambiar el rol de una cuenta eliminada.");

            // Quitarle el rol al último Admin dejaría el sistema sin nadie que lo administre.
            if (existing.Rol == Rol.Admin)
                ValidarNoEsUltimoAdmin(existing);

            // TODO (fase 2): si en algún momento la autorización pasa a apoyarse en los grupos
            // de Cognito, acá habría que replicar el cambio con AdminAddUserToGroup /
            // AdminRemoveUserFromGroup. Hoy el rol es exclusivamente nuestro, así que no aplica.
            existing.Rol = rol;
            return UsuarioDto.Create(_usuarioRepository.Update(existing));
        }

        // ─── Suspender, reactivar y eliminar ──────────────────────────────────────
        //
        // En los tres casos Cognito se toca primero y la base después: si Cognito falla no
        // cambia nada; si falla la base, se reintenta y Cognito responde como si ya estuviera
        // hecho (sus operaciones son idempotentes).

        /// <summary>
        /// Suspende una cuenta (sólo Admin, lo controla el controller). No exige saldo cero:
        /// es una medida reversible y las deudas siguen visibles y se pueden saldar con pagos.
        /// </summary>
        public async Task<UsuarioDto> SuspenderAsync(int id, int usuarioAutenticadoId, CancellationToken cancellationToken = default)
        {
            var usuario = ObtenerUsuario(id);

            if (id == usuarioAutenticadoId)
                throw new BadRequestException("No podés suspender tu propia cuenta.");

            if (usuario.Estado == EstadoUsuario.Suspendido)
                throw new BadRequestException("La cuenta ya está suspendida.");

            if (usuario.Estado == EstadoUsuario.Eliminado)
                throw new BadRequestException("No se puede suspender una cuenta eliminada.");

            ValidarNoEsUnicoOrganizador(usuario);
            ValidarNoEsUltimoAdmin(usuario);

            if (!string.IsNullOrEmpty(usuario.CognitoSub))
                await _identityProvider.DeshabilitarAsync(usuario.CognitoSub, cancellationToken);

            usuario.Estado = EstadoUsuario.Suspendido;
            return UsuarioDto.Create(_usuarioRepository.Update(usuario));
        }

        /// <summary>Reactiva una cuenta suspendida (sólo Admin). Las eliminadas no vuelven.</summary>
        public async Task<UsuarioDto> ReactivarAsync(int id, CancellationToken cancellationToken = default)
        {
            var usuario = ObtenerUsuario(id);

            if (usuario.Estado == EstadoUsuario.Eliminado)
                throw new BadRequestException("Una cuenta eliminada no se puede reactivar.");

            if (usuario.Estado != EstadoUsuario.Suspendido)
                throw new BadRequestException("La cuenta no está suspendida.");

            if (!string.IsNullOrEmpty(usuario.CognitoSub))
                await _identityProvider.HabilitarAsync(usuario.CognitoSub, cancellationToken);

            usuario.Estado = EstadoUsuario.Activo;
            return UsuarioDto.Create(_usuarioRepository.Update(usuario));
        }

        /// <summary>
        /// Elimina una cuenta: la puede eliminar su dueño o un Admin, y no se puede deshacer.
        /// El registro no se borra, porque de él cuelgan los participantes, gastos y pagos de
        /// los viajes: se conserva el nombre para el historial, se borran el email y el avatar,
        /// y se elimina la cuenta de Cognito. Quien vuelva a registrarse con ese email arranca
        /// con una cuenta nueva.
        /// </summary>
        public async Task EliminarAsync(int id, int usuarioAutenticadoId, bool esAdmin, CancellationToken cancellationToken = default)
        {
            if (!esAdmin && id != usuarioAutenticadoId)
                throw new Domain.Exceptions.UnauthorizedAccessException("Sólo podés eliminar tu propia cuenta.");

            var usuario = ObtenerUsuario(id);

            if (usuario.Estado == EstadoUsuario.Eliminado)
                throw new BadRequestException("La cuenta ya fue eliminada.");

            // A diferencia de suspender, acá sí se exige saldo cero: la cuenta no vuelve, así que
            // una deuda pendiente quedaría sin saldar para siempre.
            ValidarSinSaldosPendientes(usuario);
            ValidarNoEsUnicoOrganizador(usuario);
            ValidarNoEsUltimoAdmin(usuario);

            if (!string.IsNullOrEmpty(usuario.CognitoSub))
                await _identityProvider.EliminarAsync(usuario.CognitoSub, cancellationToken);

            var avatarAnterior = usuario.AvatarUrl;

            // El CognitoSub se conserva a propósito: mientras su token no venza, es lo que permite
            // reconocerlo y rechazarlo en vez de darle de alta una cuenta nueva.
            usuario.Email = null;
            usuario.AvatarUrl = null;
            usuario.Estado = EstadoUsuario.Eliminado;
            _usuarioRepository.Update(usuario);

            if (!string.IsNullOrWhiteSpace(avatarAnterior))
            {
                try
                {
                    await _fileStorageService.EliminarAsync(avatarAnterior, ContenedorAvatares, CancellationToken.None);
                }
                catch
                {
                    // Un borrado fallido sólo deja la foto huérfana en el bucket: la cuenta ya no la referencia.
                }
            }
        }

        private Usuario ObtenerUsuario(int id)
        {
            if (id <= 0)
                throw new BadRequestException("Id de usuario inválido.");

            return _usuarioRepository.GetById(id)
                ?? throw new NotFoundException("Usuario no encontrado.");
        }

        // Los viajes finalizados no cuentan: para finalizar un viaje ya se exige saldo cero, y
        // no necesitan organizador porque no admiten cambios.
        private List<ParticipanteViaje> ParticipacionesEnViajesActivos(int usuarioId)
        {
            return _participanteViajeRepository.GetByUsuarioId(usuarioId)
                .Where(p => p.Viaje != null && p.Viaje.Estado != "Finalizado")
                .ToList();
        }

        private void ValidarSinSaldosPendientes(Usuario usuario)
        {
            // Misma tolerancia de centavos que al finalizar un viaje.
            var conSaldo = ParticipacionesEnViajesActivos(usuario.Id)
                .Where(p => Math.Abs(p.SaldoTotal) >= 0.01m)
                .ToList();

            if (conSaldo.Count > 0)
                throw new BadRequestException(
                    $"No se puede eliminar la cuenta: tiene saldos pendientes en {NombresDeViajes(conSaldo)}. " +
                    "Primero hay que saldarlos.");
        }

        // Un viaje activo siempre necesita al menos un organizador que pueda entrar a gestionarlo.
        private void ValidarNoEsUnicoOrganizador(Usuario usuario)
        {
            var unicoOrganizadorEn = ParticipacionesEnViajesActivos(usuario.Id)
                .Where(p => p.EsOrganizador)
                .Where(p => !_participanteViajeRepository.GetByViajeId(p.ViajeId).Any(otro =>
                    otro.Id != p.Id
                    && otro.EsOrganizador
                    && otro.Usuario?.Estado == EstadoUsuario.Activo))
                .ToList();

            if (unicoOrganizadorEn.Count > 0)
                throw new BadRequestException(
                    $"Es el único organizador de {NombresDeViajes(unicoOrganizadorEn)}. " +
                    "Primero hay que nombrar a otro organizador en ese viaje.");
        }

        private void ValidarNoEsUltimoAdmin(Usuario usuario)
        {
            if (usuario.Rol != Rol.Admin)
                return;

            var hayOtroAdmin = _usuarioRepository.GetAll().Any(u =>
                u.Id != usuario.Id
                && u.Rol == Rol.Admin
                && u.Estado == EstadoUsuario.Activo);

            if (!hayOtroAdmin)
                throw new BadRequestException(
                    "Es el último administrador activo. Primero hay que darle el rol de Admin a otra cuenta.");
        }

        private static string NombresDeViajes(List<ParticipanteViaje> participaciones)
        {
            return string.Join(", ", participaciones.Select(p => $"\"{p.Viaje?.Nombre}\""));
        }

        public async Task<UsuarioDto> ActualizarAvatarAsync(
            int id,
            Stream contenido,
            long tamanio,
            int usuarioAutenticadoId,
            bool esAdmin,
            CancellationToken cancellationToken = default)
        {
            if (id <= 0)
                throw new BadRequestException("Id de usuario inválido.");

            if (!esAdmin && id != usuarioAutenticadoId)
                throw new Domain.Exceptions.UnauthorizedAccessException("Sólo podés cambiar tu propia foto de perfil.");

            var usuario = _usuarioRepository.GetById(id);
            if (usuario == null)
                throw new NotFoundException("Usuario no encontrado.");

            var extension = ValidadorImagen.ValidarYObtenerExtension(contenido, tamanio);

            // Nombre aleatorio: si se usara el Id del usuario, las fotos serían adivinables
            // y enumerables, y el bucket es de lectura pública.
            var nombreArchivo = $"{Guid.NewGuid():N}{extension}";

            var urlAnterior = usuario.AvatarUrl;

            var urlNueva = await _fileStorageService.SubirAsync(
                contenido,
                nombreArchivo,
                ValidadorImagen.ContentTypePara(extension),
                ContenedorAvatares,
                cancellationToken);

            usuario.AvatarUrl = urlNueva;
            _usuarioRepository.Update(usuario);

            // El archivo viejo se borra recién con la nueva foto ya subida y persistida: si
            // fallara antes, el usuario quedaría apuntando a un archivo inexistente. Un borrado
            // fallido acá sólo deja un huérfano en el bucket, que es el error más barato.
            if (!string.IsNullOrWhiteSpace(urlAnterior))
            {
                try
                {
                    await _fileStorageService.EliminarAsync(urlAnterior, ContenedorAvatares, cancellationToken);
                }
                catch
                {
                    // Ignorado a propósito: el avatar nuevo ya quedó guardado y funcionando.
                }
            }

            return UsuarioDto.Create(usuario);
        }

        public UsuarioDto GetOrCreateFromToken(ClaimsPrincipal principal)
        {
            var cognitoSub = principal.FindFirst("sub")?.Value;
            if (string.IsNullOrWhiteSpace(cognitoSub))
                throw new UnauthorizedException("El token no contiene el claim 'sub'.");

            // Caso normal: el usuario ya fue dado de alta en un login anterior.
            var existente = _usuarioRepository.GetByCognitoSub(cognitoSub);
            if (existente != null)
                return UsuarioDto.Create(existente);

            var email = principal.FindFirst("email")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(email))
                throw new UnauthorizedException("El token no contiene un email válido.");

            // Usuarios que ya existían antes de la migración a Cognito (por ejemplo el admin
            // inicial): se los adopta vinculándolos por email en vez de crear un duplicado,
            // así conservan su rol y todas sus relaciones con viajes, gastos y pagos.
            var porEmail = _usuarioRepository.GetUserByEmail(email);
            if (porEmail != null)
            {
                // Sin esta verificación, alguien podría poner en Cognito el email de otra
                // persona (sin confirmarlo) y quedarse con su cuenta y su rol.
                var emailVerificado = string.Equals(
                    principal.FindFirst("email_verified")?.Value, "true",
                    StringComparison.OrdinalIgnoreCase);

                if (!emailVerificado)
                    throw new UnauthorizedException(
                        "Tenés que verificar tu email antes de vincular tu cuenta.");

                // Una cuenta que ya está vinculada a otra identidad de Cognito no se reasigna.
                if (!string.IsNullOrEmpty(porEmail.CognitoSub))
                    throw new UnauthorizedException(
                        "Ese email ya está asociado a otra cuenta.");

                porEmail.CognitoSub = cognitoSub;
                return UsuarioDto.Create(_usuarioRepository.Update(porEmail));
            }

            var usuario = new Usuario(ResolverNombre(principal, email), email, cognitoSub);

            _usuarioRepository.Add(usuario);
            return UsuarioDto.Create(usuario);
        }

        /// <summary>
        /// Resuelve el nombre para mostrar a partir de los claims del id token.
        /// </summary>
        /// <remarks>
        /// A propósito no se usa "cognito:username" como respaldo: en los logins federados
        /// ese claim es un identificador interno de Cognito con el formato
        /// "google_104069820784340941073". Estaba en la cadena y era exactamente lo que
        /// terminaba guardado como nombre visible cuando faltaba "name".
        ///
        /// "name" sólo viaja si el cliente pidió el scope "profile"; los demás eslabones
        /// cubren el caso en que no esté, para no dar de alta a nadie con un nombre ilegible.
        /// </remarks>
        private static string ResolverNombre(ClaimsPrincipal principal, string email)
        {
            var name = principal.FindFirst("name")?.Value?.Trim();
            if (!string.IsNullOrWhiteSpace(name))
                return name;

            // Algunos proveedores mandan el nombre partido en vez de "name".
            var completo = string.Join(' ', new[]
            {
                principal.FindFirst("given_name")?.Value?.Trim(),
                principal.FindFirst("family_name")?.Value?.Trim()
            }.Where(p => !string.IsNullOrWhiteSpace(p)));

            if (!string.IsNullOrWhiteSpace(completo))
                return completo;

            // Último recurso: la parte local del email, más presentable que el email entero.
            var local = email.Split('@')[0].Trim();
            return string.IsNullOrWhiteSpace(local) ? "Usuario" : local;
        }
    }
}
