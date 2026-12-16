using Application.Interfaces;
using Application.Models;
using Domain.Entities;
using Domain.Enums;
using Domain.Exceptions;
using Domain.Interfaces;

namespace Application.Services
{
    /// <summary>
    /// Arma la línea de tiempo del viaje sin tablas propias: cada evento se reconstruye
    /// desde los registros que ya existen (viaje, invitaciones, gastos y pagos).
    /// Lo que no deja rastro en la base (quitar a un participante, finalizar o reabrir
    /// el viaje) no aparece como evento; el estado actual viene en <see cref="HistorialViajeDto.Estado"/>.
    /// </summary>
    public class HistorialViajeService : IHistorialViajeService
    {
        private const string NombreDesconocido = "Usuario eliminado";

        // Mismos contenedores y vigencia que usan GastoService y PagoService para sus comprobantes.
        private const string ContenedorComprobantesGasto = "comprobantes";
        private const string ContenedorComprobantesPago = "pagos";
        private static readonly TimeSpan VigenciaUrlComprobante = TimeSpan.FromMinutes(15);

        // Desempate para eventos con la misma fecha: el orden lógico en que ocurren.
        private static readonly Dictionary<string, int> OrdenPorTipo = new()
        {
            [TiposEventoHistorial.ViajeCreado] = 0,
            [TiposEventoHistorial.InvitacionEnviada] = 1,
            [TiposEventoHistorial.InvitacionAceptada] = 2,
            [TiposEventoHistorial.InvitacionRechazada] = 2,
            [TiposEventoHistorial.GastoRegistrado] = 3,
            [TiposEventoHistorial.PagoRegistrado] = 4,
        };

        private readonly IViajeRepository _viajeRepository;
        private readonly IParticipanteViajeRepository _participanteViajeRepository;
        private readonly IInvitacionRepository _invitacionRepository;
        private readonly IGastoRepository _gastoRepository;
        private readonly IPagoRepository _pagoRepository;
        private readonly IUsuarioRepository _usuarioRepository;
        private readonly IFileStorageService _fileStorage;

        public HistorialViajeService(
            IViajeRepository viajeRepository,
            IParticipanteViajeRepository participanteViajeRepository,
            IInvitacionRepository invitacionRepository,
            IGastoRepository gastoRepository,
            IPagoRepository pagoRepository,
            IUsuarioRepository usuarioRepository,
            IFileStorageService fileStorage)
        {
            _fileStorage = fileStorage;
            _viajeRepository = viajeRepository;
            _participanteViajeRepository = participanteViajeRepository;
            _invitacionRepository = invitacionRepository;
            _gastoRepository = gastoRepository;
            _pagoRepository = pagoRepository;
            _usuarioRepository = usuarioRepository;
        }

        public HistorialViajeDto ObtenerHistorial(int viajeId, int usuarioAutenticadoId, bool esAdmin)
        {
            if (viajeId <= 0)
                throw new BadRequestException("Id de viaje inválido.");

            if (usuarioAutenticadoId <= 0)
                throw new UnauthorizedException("Usuario no autenticado.");

            var viaje = _viajeRepository.GetById(viajeId)
                ?? throw new NotFoundException("Viaje no encontrado.");

            var participantes = _participanteViajeRepository.GetByViajeId(viajeId);

            if (!esAdmin && !participantes.Any(p => p.UsuarioId == usuarioAutenticadoId))
                throw new Domain.Exceptions.UnauthorizedAccessException("No pertenecés a este viaje.");

            // Gastos y pagos guardan el Id de ParticipanteViaje, no el del usuario.
            var participantesPorId = participantes.ToDictionary(p => p.Id);

            var eventos = new List<EventoHistorialDto>();
            eventos.AddRange(EventosDeCreacion(viaje, participantes));
            eventos.AddRange(EventosDeInvitaciones(viajeId));
            eventos.AddRange(EventosDeGastos(viajeId, participantesPorId));
            eventos.AddRange(EventosDePagos(viajeId, participantesPorId));

            return new HistorialViajeDto
            {
                ViajeId = viaje.Id,
                Estado = viaje.Estado,
                Eventos = eventos
                    .OrderBy(e => e.Fecha)
                    .ThenBy(e => OrdenPorTipo[e.Tipo])
                    .ToList()
            };
        }

        private static IEnumerable<EventoHistorialDto> EventosDeCreacion(Viaje viaje, List<ParticipanteViaje> participantes)
        {
            // El creador entra como organizador en la misma transacción que el viaje,
            // así que es el participante más antiguo. Si ya no está, el evento va sin autor.
            var creador = participantes
                .OrderBy(p => p.FechaIngreso)
                .ThenBy(p => p.Id)
                .FirstOrDefault();

            yield return new EventoHistorialDto
            {
                Tipo = TiposEventoHistorial.ViajeCreado,
                Fecha = EnUtc(viaje.FechaCreacion),
                UsuarioId = creador?.UsuarioId,
                UsuarioNombre = creador?.Usuario?.Nombre ?? NombreDesconocido,
                Titulo = viaje.Nombre,
                ReferenciaId = viaje.Id
            };
        }

        private IEnumerable<EventoHistorialDto> EventosDeInvitaciones(int viajeId)
        {
            var invitaciones = _invitacionRepository.GetAll()
                .Where(i => i.ViajeId == viajeId)
                .ToList();

            // El email del invitado no se expone: se muestra su nombre si tiene cuenta.
            var usuariosPorEmail = invitaciones
                .Select(i => i.EmailInvitado)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToDictionary(e => e, e => _usuarioRepository.GetUserByEmail(e), StringComparer.OrdinalIgnoreCase);

            foreach (var invitacion in invitaciones)
            {
                var invitado = usuariosPorEmail[invitacion.EmailInvitado];

                yield return new EventoHistorialDto
                {
                    Tipo = TiposEventoHistorial.InvitacionEnviada,
                    Fecha = EnUtc(invitacion.FechaCreacion),
                    UsuarioId = invitacion.UsuarioInvitadorId,
                    UsuarioNombre = invitacion.UsuarioInvitador?.Nombre ?? NombreDesconocido,
                    DestinatarioUsuarioId = invitado?.Id,
                    DestinatarioNombre = invitado?.Nombre,
                    ReferenciaId = invitacion.Id
                };

                var respondida = invitacion.Estado is EstadoInvitacion.Aceptada or EstadoInvitacion.Rechazada;
                if (!respondida || invitacion.FechaRespuesta == null)
                    continue;

                yield return new EventoHistorialDto
                {
                    Tipo = invitacion.Estado == EstadoInvitacion.Aceptada
                        ? TiposEventoHistorial.InvitacionAceptada
                        : TiposEventoHistorial.InvitacionRechazada,
                    Fecha = EnUtc(invitacion.FechaRespuesta.Value),
                    UsuarioId = invitado?.Id,
                    UsuarioNombre = invitado?.Nombre ?? NombreDesconocido,
                    DestinatarioUsuarioId = invitacion.UsuarioInvitadorId,
                    DestinatarioNombre = invitacion.UsuarioInvitador?.Nombre,
                    ReferenciaId = invitacion.Id
                };
            }
        }

        private IEnumerable<EventoHistorialDto> EventosDeGastos(int viajeId, Dictionary<int, ParticipanteViaje> participantesPorId)
        {
            foreach (var gasto in _gastoRepository.GetByViajeId(viajeId))
            {
                participantesPorId.TryGetValue(gasto.ParticipanteId, out var pagador);

                yield return new EventoHistorialDto
                {
                    Tipo = TiposEventoHistorial.GastoRegistrado,
                    Fecha = EnUtc(gasto.Fecha),
                    UsuarioId = pagador?.UsuarioId,
                    UsuarioNombre = pagador?.Usuario?.Nombre ?? NombreDesconocido,
                    Titulo = gasto.Descripcion,
                    Monto = gasto.Monto,
                    TipoDivision = gasto.TipoDivision.ToString(),
                    Categoria = gasto.Categoria,
                    ComprobanteUrl = UrlComprobante(gasto.ComprobanteKey, ContenedorComprobantesGasto),
                    ReferenciaId = gasto.Id
                };
            }
        }

        private IEnumerable<EventoHistorialDto> EventosDePagos(int viajeId, Dictionary<int, ParticipanteViaje> participantesPorId)
        {
            foreach (var pago in _pagoRepository.GetByViajeId(viajeId))
            {
                participantesPorId.TryGetValue(pago.RemitenteId, out var remitente);
                participantesPorId.TryGetValue(pago.DestinatarioId, out var destinatario);

                yield return new EventoHistorialDto
                {
                    Tipo = TiposEventoHistorial.PagoRegistrado,
                    Fecha = EnUtc(pago.Fecha),
                    UsuarioId = remitente?.UsuarioId,
                    UsuarioNombre = remitente?.Usuario?.Nombre ?? NombreDesconocido,
                    DestinatarioUsuarioId = destinatario?.UsuarioId,
                    DestinatarioNombre = destinatario?.Usuario?.Nombre ?? NombreDesconocido,
                    Monto = pago.Monto,
                    Metodo = pago.Metodo,
                    ComprobanteUrl = UrlComprobante(pago.ComprobanteKey, ContenedorComprobantesPago),
                    ReferenciaId = pago.Id
                };
            }
        }

        // Cualquier participante del viaje puede ver los comprobantes de gastos y pagos, igual
        // que en GastoService y PagoService; quien llega acá ya pasó ese control.
        private string? UrlComprobante(string? key, string contenedor) =>
            string.IsNullOrEmpty(key)
                ? null
                : _fileStorage.ObtenerUrlFirmada(key, contenedor, VigenciaUrlComprobante);

        // La API guarda las fechas en UTC, pero EF las devuelve sin Kind: se marca para que
        // el JSON salga con "Z" y el front las convierta bien a la hora local.
        private static DateTime EnUtc(DateTime fecha) =>
            fecha.Kind == DateTimeKind.Utc ? fecha : DateTime.SpecifyKind(fecha, DateTimeKind.Utc);
    }
}
