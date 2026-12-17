using Application.Interfaces;
using Application.Models;
using Application.Models.Requests;
using Domain.Entities;
using Domain.Exceptions;
using Domain.Interfaces;

namespace Application.Services
{
    public class ViajeService : IViajeService
    {
        private const string ContenedorPortadas = "portadas";
        private const long TamanioMaximoPortadaBytes = 5 * 1024 * 1024; // 5 MB
        private static readonly TimeSpan VigenciaUrlPortada = TimeSpan.FromMinutes(15);

        private readonly IViajeRepository _viajeRepository;
        private readonly IParticipanteViajeRepository _participanteViajeRepository;
        private readonly IGastoRepository _gastoRepository;
        private readonly IPagoRepository _pagoRepository;
        private readonly IFileStorageService _fileStorageService;
        private readonly IUnitOfWork _unitOfWork;
        private readonly INotificacionRepository _notificacionRepository;

        public ViajeService(
            IViajeRepository viajeRepository,
            IParticipanteViajeRepository participanteViajeRepository,
            IGastoRepository gastoRepository,
            IPagoRepository pagoRepository,
            IFileStorageService fileStorageService,
            IUnitOfWork unitOfWork,
            INotificacionRepository notificacionRepository)
        {
            _notificacionRepository = notificacionRepository;
            _viajeRepository = viajeRepository;
            _participanteViajeRepository = participanteViajeRepository;
            _gastoRepository = gastoRepository;
            _pagoRepository = pagoRepository;
            _fileStorageService = fileStorageService;
            _unitOfWork = unitOfWork;
        }

        public ViajeDto Add(ViajeRequest request, int userIdClaim)
        {
            ValidarSolicitudDeViaje(request, userIdClaim);

            var viaje = new Viaje(
                request.Nombre!.Trim(),
                (request.Descripcion ?? string.Empty).Trim(),
                request.Moneda!.Trim(),
                request.FechaInicio,
                request.FechaFin
            );

            // Juntos: un viaje sin su organizador quedaría sin nadie que pueda gestionarlo.
            _unitOfWork.EjecutarEnTransaccion(() =>
            {
                _viajeRepository.Add(viaje);

                var participante = new ParticipanteViaje(userIdClaim, viaje.Id, true);
                _participanteViajeRepository.Add(participante);
            });

            return ViajeDto.Create(viaje);
        }

        public List<ViajeDto> Get(int userId, bool esAdmin)
        {
            if (userId <= 0)
                throw new UnauthorizedException("Usuario no autenticado.");

            var viajes = _viajeRepository.GetAll();

            if (!esAdmin)
            {
                var viajesDelUsuario = _participanteViajeRepository.GetByUsuarioId(userId)
                    .Select(pv => pv.ViajeId)
                    .ToList();

                viajes = viajes.Where(v => viajesDelUsuario.Contains(v.Id)).ToList();
            }

            // La URL firmada se genera acá, no antes: quien llega a este punto ya pasó el
            // filtro de participante/Admin de arriba, así que es el único que se la lleva.
            return viajes.Select(v => ViajeDto.Create(v, ObtenerUrlPortada(v))).ToList();
        }

        public ViajeDto? GetById(int id, int userId, bool esAdmin)
        {
            if (id <= 0)
                throw new BadRequestException("Id de viaje inválido.");

            if (userId <= 0)
                throw new UnauthorizedException("Usuario no autenticado.");

            var viaje = _viajeRepository.GetById(id);
            if (viaje == null)
                throw new NotFoundException("Viaje no encontrado.");

            if (!esAdmin)
            {
                var participante = _participanteViajeRepository.GetByIds(userId, id);
                if (participante == null)
                    throw new Domain.Exceptions.UnauthorizedAccessException("No pertenecés a este viaje.");
            }

            return ViajeDto.Create(viaje, ObtenerUrlPortada(viaje));
        }

        public ViajeDto Update(int id, ViajeRequest request, int usuarioAutenticadoId, bool esAdmin)
        {
            if (id <= 0)
                throw new BadRequestException("Id de viaje inválido.");

            ValidarSolicitudDeViaje(request, usuarioAutenticadoId);

            var viaje = _viajeRepository.GetById(id);
            if (viaje == null)
                throw new NotFoundException("Viaje no encontrado.");

            if (!esAdmin)
            {
                var participante = _participanteViajeRepository.GetByIds(usuarioAutenticadoId, id);
                if (participante == null || !participante.EsOrganizador)
                    throw new Domain.Exceptions.UnauthorizedAccessException(
                        "Sólo el organizador del viaje puede editarlo.");
            }

            if (viaje.Estado == "Finalizado")
                throw new BadRequestException("El viaje está finalizado y no admite modificaciones.");

            var monedaNueva = request.Moneda!.Trim();

            // Cambiar la moneda con movimientos cargados dejaría montos y saldos en una
            // moneda distinta a la que figuran: sólo se permite mientras el viaje esté vacío.
            if (!string.Equals(viaje.Moneda, monedaNueva, StringComparison.OrdinalIgnoreCase)
                && (_gastoRepository.GetByViajeId(id).Any() || _pagoRepository.GetByViajeId(id).Any()))
                throw new BadRequestException(
                    "No se puede cambiar la moneda de un viaje que ya tiene gastos o pagos registrados.");

            viaje.Nombre = request.Nombre!.Trim();
            viaje.Descripcion = (request.Descripcion ?? string.Empty).Trim();
            viaje.Moneda = monedaNueva;
            viaje.FechaInicio = request.FechaInicio;
            viaje.FechaFin = request.FechaFin;

            _viajeRepository.Update(viaje);

            NotificarAlGrupo(viaje, usuarioAutenticadoId,
                actor => $"{actor} editó la información del viaje {viaje.Nombre}.");

            return ViajeDto.Create(viaje, ObtenerUrlPortada(viaje));
        }

        public ViajeDto Finalizar(int id, int usuarioAutenticadoId, bool esAdmin)
        {
            if (id <= 0)
                throw new BadRequestException("Id de viaje inválido.");

            var viaje = _viajeRepository.GetById(id);
            if (viaje == null)
                throw new NotFoundException("Viaje no encontrado.");

            if (!esAdmin)
            {
                var participante = _participanteViajeRepository.GetByIds(usuarioAutenticadoId, id);
                if (participante == null || !participante.EsOrganizador)
                    throw new Domain.Exceptions.UnauthorizedAccessException(
                        "Sólo el organizador del viaje puede finalizarlo.");
            }

            if (viaje.Estado == "Finalizado")
                throw new BadRequestException("El viaje ya está finalizado.");

            // No se puede cerrar un viaje con deudas sin saldar.
            var haySaldosPendientes = _participanteViajeRepository.GetByViajeId(id)
                .Any(p => Math.Abs(p.SaldoTotal) >= 0.01m);
            if (haySaldosPendientes)
                throw new BadRequestException("No se puede finalizar el viaje: hay saldos pendientes.");

            viaje.Estado = "Finalizado";
            _viajeRepository.Update(viaje);

            NotificarAlGrupo(viaje, usuarioAutenticadoId,
                actor => $"{actor} finalizó el viaje {viaje.Nombre}. Todas las cuentas quedaron saldadas.");

            return ViajeDto.Create(viaje, ObtenerUrlPortada(viaje));
        }

        public ViajeDto Reabrir(int id, int usuarioAutenticadoId, bool esAdmin)
        {
            if (id <= 0)
                throw new BadRequestException("Id de viaje inválido.");

            var viaje = _viajeRepository.GetById(id);
            if (viaje == null)
                throw new NotFoundException("Viaje no encontrado.");

            if (!esAdmin)
            {
                var participante = _participanteViajeRepository.GetByIds(usuarioAutenticadoId, id);
                if (participante == null || !participante.EsOrganizador)
                    throw new Domain.Exceptions.UnauthorizedAccessException(
                        "Sólo el organizador del viaje puede reabrirlo.");
            }

            if (viaje.Estado != "Finalizado")
                throw new BadRequestException("El viaje ya está activo.");

            viaje.Estado = "Activo";
            _viajeRepository.Update(viaje);

            NotificarAlGrupo(viaje, usuarioAutenticadoId,
                actor => $"{actor} reabrió el viaje {viaje.Nombre}. Ya se pueden cargar gastos y pagos de nuevo.");

            return ViajeDto.Create(viaje, ObtenerUrlPortada(viaje));
        }

        /// <summary>
        /// Sólo puede borrar el viaje el organizador o un Admin.
        /// </summary>
        public async Task DeleteAsync(int id, int usuarioAutenticadoId, bool esAdmin, CancellationToken cancellationToken = default)
        {
            if (id <= 0)
                throw new BadRequestException("Id de viaje inválido.");

            var viaje = _viajeRepository.GetById(id);
            if (viaje == null)
                throw new NotFoundException("Viaje no encontrado.");

            if (!esAdmin)
            {
                var participante = _participanteViajeRepository.GetByIds(usuarioAutenticadoId, id);
                if (participante == null || !participante.EsOrganizador)
                    throw new Domain.Exceptions.UnauthorizedAccessException(
                        "Sólo el organizador del viaje puede eliminarlo.");
            }

            // Los participantes se leen antes de borrar: después ya no existen.
            var participantes = _participanteViajeRepository.GetByViajeId(id);

            _viajeRepository.Delete(id);

            // Sin viaje asociado: ya no hay nada que abrir.
            NotificarAlGrupo(participantes, usuarioAutenticadoId,
                actor => $"{actor} eliminó el viaje {viaje.Nombre}.", viajeId: null);

            // Se borra después de confirmar el Delete: si el borrado del registro fallara,
            // no queremos habernos quedado sin la portada de un viaje que sigue existiendo.
            if (!string.IsNullOrWhiteSpace(viaje.PortadaKey))
            {
                try
                {
                    await _fileStorageService.EliminarPorKeyAsync(viaje.PortadaKey, ContenedorPortadas, cancellationToken);
                }
                catch
                {
                    // Ignorado a propósito: el viaje ya se borró: un huérfano en el bucket
                    // privado es el error más barato, y nadie más puede ni leerlo.
                }
            }
        }

        /// <summary>
        /// Reemplaza la foto de portada. Sólo puede hacerlo el organizador del viaje o un Admin.
        /// </summary>
        public async Task<ViajeDto> ActualizarPortadaAsync(
            int id,
            Stream contenido,
            long tamanio,
            int usuarioAutenticadoId,
            bool esAdmin,
            CancellationToken cancellationToken = default)
        {
            if (id <= 0)
                throw new BadRequestException("Id de viaje inválido.");

            var viaje = _viajeRepository.GetById(id);
            if (viaje == null)
                throw new NotFoundException("Viaje no encontrado.");

            if (!esAdmin)
            {
                var participante = _participanteViajeRepository.GetByIds(usuarioAutenticadoId, id);
                if (participante == null || !participante.EsOrganizador)
                    throw new Domain.Exceptions.UnauthorizedAccessException(
                        "Sólo el organizador del viaje puede cambiar la portada.");
            }

            var extension = ValidadorImagen.ValidarYObtenerExtension(contenido, tamanio, TamanioMaximoPortadaBytes);

            // Nombre aleatorio: aunque el bucket es privado, no hay razón para que la key
            // sea adivinable (Id del viaje, por ejemplo).
            var nombreArchivo = $"{Guid.NewGuid():N}{extension}";

            var keyAnterior = viaje.PortadaKey;

            var keyNueva = await _fileStorageService.SubirPrivadoAsync(
                contenido,
                nombreArchivo,
                ValidadorImagen.ContentTypePara(extension),
                ContenedorPortadas,
                cancellationToken);

            viaje.PortadaKey = keyNueva;
            _viajeRepository.Update(viaje);

            if (!string.IsNullOrWhiteSpace(keyAnterior))
            {
                try
                {
                    await _fileStorageService.EliminarPorKeyAsync(keyAnterior, ContenedorPortadas, cancellationToken);
                }
                catch
                {
                    // Ignorado a propósito: la portada nueva ya quedó guardada y funcionando.
                }
            }

            return ViajeDto.Create(viaje, ObtenerUrlPortada(viaje));
        }

        // Avisa a todos los participantes del viaje menos a quien hizo el cambio.
        private void NotificarAlGrupo(Viaje viaje, int usuarioAutenticadoId, Func<string, string> mensaje) =>
            NotificarAlGrupo(_participanteViajeRepository.GetByViajeId(viaje.Id), usuarioAutenticadoId, mensaje, viaje.Id);

        private void NotificarAlGrupo(List<ParticipanteViaje> participantes, int usuarioAutenticadoId,
            Func<string, string> mensaje, int? viajeId)
        {
            // Un Admin puede actuar sin ser parte del viaje: ahí no hay nombre que mostrar.
            var actor = participantes.FirstOrDefault(p => p.UsuarioId == usuarioAutenticadoId)?.Usuario?.Nombre
                ?? "Un administrador";
            var texto = mensaje(actor);

            foreach (var participante in participantes)
            {
                if (participante.UsuarioId == usuarioAutenticadoId) continue;
                _notificacionRepository.Add(new Notificacion(participante.UsuarioId, texto, viajeId));
            }
        }

        private string? ObtenerUrlPortada(Viaje viaje)
        {
            return string.IsNullOrWhiteSpace(viaje.PortadaKey)
                ? null
                : _fileStorageService.ObtenerUrlFirmada(viaje.PortadaKey, ContenedorPortadas, VigenciaUrlPortada);
        }

        private static void ValidarSolicitudDeViaje(ViajeRequest request, int userIdClaim)
        {
            if (request == null)
                throw new BadRequestException("Solicitud de viaje inválida.");

            if (userIdClaim <= 0)
                throw new UnauthorizedException("Usuario no autenticado.");

            if (string.IsNullOrWhiteSpace(request.Nombre))
                throw new BadRequestException("El nombre del viaje es obligatorio.");

            if (string.IsNullOrWhiteSpace(request.Moneda))
                throw new BadRequestException("La moneda del viaje es obligatoria.");

            if (request.FechaInicio.HasValue && request.FechaFin.HasValue && request.FechaFin < request.FechaInicio)
                throw new BadRequestException("La fecha de fin no puede ser anterior a la de inicio.");
        }
    }
}
