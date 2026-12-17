using Domain.Entities;
using Domain.Exceptions;
using Domain.Interfaces;
using Application.Interfaces;
using Application.Models.Requests;
using Application.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Application.Services
{
    public class PagoService : IPagoService
    {
        private readonly IPagoRepository _pagoRepository;
        private readonly IGastoRepository _gastoRepository;
        private readonly IDetalleGastoRepository _detalleGastoRepository;
        private readonly IParticipanteViajeRepository _participanteRepository;
        private readonly INotificacionRepository _notificacionRepository;
        private readonly IUsuarioRepository _usuarioRepository;
        private readonly IViajeRepository _viajeRepository;
        private readonly IFileStorageService _fileStorage;
        private readonly IUnitOfWork _unitOfWork;
        private readonly ILiquidacionRepository _liquidacionRepository;

        private const string ContenedorComprobantes = "pagos";
        // Método de los tramos de una liquidación entre intermedios (el primer tramo lleva el real).
        // No es "Compensación": el front ya le da otro significado.
        private const string MetodoTramoLiquidacion = "Liquidación";
        private const long TamanioMaximoComprobanteBytes = 5 * 1024 * 1024; // 5 MB
        private static readonly TimeSpan VigenciaUrlComprobante = TimeSpan.FromMinutes(15);

        public PagoService(
            IPagoRepository pagoRepository,
            IGastoRepository gastoRepository,
            IDetalleGastoRepository detalleGastoRepository,
            IParticipanteViajeRepository participanteRepository,
            INotificacionRepository notificacionRepository,
            IUsuarioRepository usuarioRepository,
            IViajeRepository viajeRepository,
            IFileStorageService fileStorage,
            IUnitOfWork unitOfWork,
            ILiquidacionRepository liquidacionRepository)
        {
            _fileStorage = fileStorage;
            _unitOfWork = unitOfWork;
            _liquidacionRepository = liquidacionRepository;
            _pagoRepository = pagoRepository;
            _gastoRepository = gastoRepository;
            _detalleGastoRepository = detalleGastoRepository;
            _participanteRepository = participanteRepository;
            _notificacionRepository = notificacionRepository;
            _usuarioRepository = usuarioRepository;
            _viajeRepository = viajeRepository;
        }

        // Todos los pagos de todos los viajes: el controller lo restringe a Admin.
        public List<PagoDto> GetAll()
        {
            List<Pago> pagos = _pagoRepository.GetAll();
            return PagoDto.CreateList(pagos);
        }

        public PagoDto GetById(int id, int usuarioId, bool esAdmin)
        {
            Pago pago = _pagoRepository.GetById(id);
            if (pago == null)
                throw new NotFoundException("Pago no encontrado");

            ValidarMiembroDelViaje(pago.ViajeId, usuarioId, esAdmin);
            return PagoDto.Create(pago);
        }


        // Cada alta, edición o baja de un pago toca varios detalles y saldos con guardados
        // separados: van en una transacción para que un error a mitad de camino no deje la mitad
        // aplicada (por ejemplo, un detalle marcado como pagado sin el Pago que lo respalde).
        public PagoDto PagarSimple(PagoSimpleRequest request, int usuarioId, bool esAdmin) =>
            _unitOfWork.EjecutarEnTransaccion(() => PagarSimpleSinTransaccion(request, usuarioId, esAdmin));

        public PagoDto PagarMultiple(PagoMultipleRequest request, int usuarioId, bool esAdmin) =>
            _unitOfWork.EjecutarEnTransaccion(() => PagarMultipleSinTransaccion(request, usuarioId, esAdmin));

        public PagoDto ActualizarSimple(int id, PagoSimpleRequest request, int usuarioId, bool esAdmin) =>
            _unitOfWork.EjecutarEnTransaccion(() => ActualizarSimpleSinTransaccion(id, request, usuarioId, esAdmin));

        public PagoDto ActualizarMultiple(int id, PagoMultipleRequest request, int usuarioId, bool esAdmin) =>
            _unitOfWork.EjecutarEnTransaccion(() => ActualizarMultipleSinTransaccion(id, request, usuarioId, esAdmin));

        private PagoDto PagarSimpleSinTransaccion(PagoSimpleRequest request, int usuarioId, bool esAdmin)
        {
            ValidarPagoBase(request);
            if (request.DetalleGastoId <= 0)
                throw new BadRequestException("DetalleGastoId debe ser válido");

            ValidarPermisoRegistro(request.ViajeId, request.ParticipanteId, request.DestinatarioId, usuarioId, esAdmin);
            ValidarGrupoPago(request.GrupoPagoId, request.ViajeId, usuarioId, esAdmin);
            ObtenerViajeActivo(request.ViajeId);

            var remitente = _participanteRepository.GetById(request.ParticipanteId)
                ?? throw new NotFoundException("Participante remitente no encontrado");
            var destinatario = _participanteRepository.GetById(request.DestinatarioId)
                ?? throw new NotFoundException("Participante destinatario no encontrado");

            ValidarParticipantesDelViaje(remitente, destinatario, request.ViajeId);

            var pago = new Pago(
                request.ParticipanteId,
                request.DestinatarioId,
                request.ViajeId,
                request.Monto!.Value,
                request.Metodo
            );

            var detalles = ActualizarDetallesGasto(
                [new PagoDetalleGastoItem { DetalleGastoId = request.DetalleGastoId, Monto = request.Monto!.Value }],
                remitente,
                destinatario,
                request.ViajeId
            );
            pago.GrupoPagoId = request.GrupoPagoId;
            pago.DetallesPagados = detalles;

            _pagoRepository.Add(pago);
            EnviarNotificacion(remitente, destinatario, pago);
            NotificarSiQuedoSaldado(request.ViajeId);

            return PagoDto.Create(pago);
        }

        private PagoDto PagarMultipleSinTransaccion(PagoMultipleRequest request, int usuarioId, bool esAdmin)
        {
            ValidarPagoBase(request);
            if (request.DetallesPagados == null || request.DetallesPagados.Count == 0)
                throw new BadRequestException("Debe especificar al menos un DetalleGasto a pagar");

            ValidarMontoDetalles(request.DetallesPagados, request.Monto!.Value);

            ValidarPermisoRegistro(request.ViajeId, request.ParticipanteId, request.DestinatarioId, usuarioId, esAdmin);
            ValidarGrupoPago(request.GrupoPagoId, request.ViajeId, usuarioId, esAdmin);
            ObtenerViajeActivo(request.ViajeId);

            var remitente = _participanteRepository.GetById(request.ParticipanteId)
                ?? throw new NotFoundException("Participante remitente no encontrado");
            var destinatario = _participanteRepository.GetById(request.DestinatarioId)
                ?? throw new NotFoundException("Participante destinatario no encontrado");

            ValidarParticipantesDelViaje(remitente, destinatario, request.ViajeId);

            var pago = new Pago(
                request.ParticipanteId,
                request.DestinatarioId,
                request.ViajeId,
                request.Monto!.Value,
                request.Metodo
            );

            var detalles = ActualizarDetallesGasto(request.DetallesPagados, remitente, destinatario, request.ViajeId);
            pago.GrupoPagoId = request.GrupoPagoId;
            pago.DetallesPagados = detalles;

            _pagoRepository.Add(pago);
            EnviarNotificacion(remitente, destinatario, pago);
            NotificarSiQuedoSaldado(request.ViajeId);

            return PagoDto.Create(pago);
        }

        // El remitente es quien debe (dueño del detalle) y el destinatario quien pagó el gasto.
        private List<PagoDetalle> ActualizarDetallesGasto(List<PagoDetalleGastoItem> detallesPagados, ParticipanteViaje remitente, ParticipanteViaje destinatario, int viajeId)
        {
            var detallesEntidades = new List<PagoDetalle>();

            foreach (var detalle in detallesPagados)
            {
                if (detalle.Monto <= 0)
                    throw new BadRequestException($"El monto del ítem DetalleGasto {detalle.DetalleGastoId} debe ser mayor a 0");

                var detalleGasto = _detalleGastoRepository.GetById(detalle.DetalleGastoId)
                    ?? throw new NotFoundException($"DetalleGasto {detalle.DetalleGastoId} no encontrado");

                var gastoDelDetalle = _gastoRepository.GetById(detalleGasto.GastoId)
                    ?? throw new NotFoundException($"Gasto asociado al DetalleGasto {detalle.DetalleGastoId} no encontrado");

                if (gastoDelDetalle.ViajeId != viajeId)
                    throw new BadRequestException($"El DetalleGasto {detalle.DetalleGastoId} no pertenece al viaje indicado");

                if (detalleGasto.ParticipanteId != remitente.Id)
                    throw new BadRequestException($"El DetalleGasto {detalle.DetalleGastoId} no corresponde al remitente del pago");

                if (gastoDelDetalle.ParticipanteId != destinatario.Id)
                    throw new BadRequestException($"El gasto del DetalleGasto {detalle.DetalleGastoId} no fue pagado por el destinatario");

                if (detalle.Monto > detalleGasto.SaldoPendiente)
                    throw new BadRequestException(
                        $"El monto a pagar ({detalle.Monto}) excede lo adeudado ({detalleGasto.SaldoPendiente}) en DetalleGasto {detalle.DetalleGastoId}");

                detalleGasto.MontoPagado += detalle.Monto;
                _detalleGastoRepository.Update(detalleGasto);

                remitente.SaldoTotal += detalle.Monto;
                destinatario.SaldoTotal -= detalle.Monto;
                detallesEntidades.Add(new PagoDetalle(detalleGasto.Id, detalle.Monto) { DetalleGasto = detalleGasto });
            }

            _participanteRepository.Update(remitente);
            _participanteRepository.Update(destinatario);
            return detallesEntidades;
        }

        private PagoDto ActualizarSimpleSinTransaccion(int id, PagoSimpleRequest request, int usuarioId, bool esAdmin)
        {
            ValidarPagoBase(request);
            if (request.DetalleGastoId <= 0)
                throw new BadRequestException("DetalleGastoId debe ser válido");

            var existing = _pagoRepository.GetById(id)
                ?? throw new NotFoundException("Pago no encontrado");

            ValidarEdicion(existing, request, usuarioId, esAdmin);
            ObtenerViajeActivo(request.ViajeId);

            var remitente = _participanteRepository.GetById(request.ParticipanteId)
                ?? throw new NotFoundException("Participante remitente no encontrado");
            var destinatarioNuevo = _participanteRepository.GetById(request.DestinatarioId)
                ?? throw new NotFoundException("Participante destinatario no encontrado");

            ValidarParticipantesDelViaje(remitente, destinatarioNuevo, request.ViajeId);

            var destinatarioAnterior = _participanteRepository.GetById(existing.DestinatarioId)
                ?? throw new NotFoundException("Participante destinatario anterior no encontrado");

            RevertirDetallesGasto(existing.DetallesPagados.ToList(), destinatarioAnterior);

            ActualizarCamposPago(existing, request);

            var detalles = ActualizarDetallesGasto(
                [new PagoDetalleGastoItem { DetalleGastoId = request.DetalleGastoId, Monto = request.Monto!.Value }],
                remitente,
                destinatarioNuevo,
                request.ViajeId
            );
            ReemplazarDetalles(existing, detalles);

            EnviarNotificacion(remitente, destinatarioNuevo, existing);
            return PagoDto.Create(_pagoRepository.Update(existing));
        }

        private PagoDto ActualizarMultipleSinTransaccion(int id, PagoMultipleRequest request, int usuarioId, bool esAdmin)
        {
            ValidarPagoBase(request);
            if (request.DetallesPagados == null || request.DetallesPagados.Count == 0)
                throw new BadRequestException("Debe especificar al menos un DetalleGasto a pagar");

            ValidarMontoDetalles(request.DetallesPagados, request.Monto!.Value);

            var existing = _pagoRepository.GetById(id)
                ?? throw new NotFoundException("Pago no encontrado");

            ValidarEdicion(existing, request, usuarioId, esAdmin);
            ObtenerViajeActivo(request.ViajeId);

            var remitente = _participanteRepository.GetById(request.ParticipanteId)
                ?? throw new NotFoundException("Participante remitente no encontrado");
            var destinatarioNuevo = _participanteRepository.GetById(request.DestinatarioId)
                ?? throw new NotFoundException("Participante destinatario no encontrado");

            ValidarParticipantesDelViaje(remitente, destinatarioNuevo, request.ViajeId);

            var destinatarioAnterior = _participanteRepository.GetById(existing.DestinatarioId)
                ?? throw new NotFoundException("Participante destinatario anterior no encontrado");

            RevertirDetallesGasto(existing.DetallesPagados.ToList(), destinatarioAnterior);

            ActualizarCamposPago(existing, request);

            var detalles = ActualizarDetallesGasto(request.DetallesPagados, remitente, destinatarioNuevo, request.ViajeId);
            ReemplazarDetalles(existing, detalles);

            EnviarNotificacion(remitente, destinatarioNuevo, existing);
            return PagoDto.Create(_pagoRepository.Update(existing));
        }

        private void ActualizarCamposPago(Pago pago, PagoBaseRequest request)
        {
            pago.RemitenteId = request.ParticipanteId;
            pago.DestinatarioId = request.DestinatarioId;
            pago.ViajeId = request.ViajeId;
            pago.Monto = request.Monto!.Value;
            pago.Metodo = request.Metodo;
            pago.GrupoPagoId = request.GrupoPagoId ?? pago.GrupoPagoId;
        }

        // Revierte exactamente lo que aportó este pago a cada detalle (PagoDetalle.Monto),
        // sin tocar lo que hayan aportado otros pagos al mismo detalle.
        private void RevertirDetallesGasto(List<PagoDetalle> aplicaciones, ParticipanteViaje destinatarioAnterior)
        {
            foreach (var aplicacion in aplicaciones)
            {
                var detalleGasto = _detalleGastoRepository.GetById(aplicacion.DetalleGastoId)
                    ?? throw new NotFoundException($"DetalleGasto {aplicacion.DetalleGastoId} no encontrado");

                detalleGasto.MontoPagado -= aplicacion.Monto;
                if (detalleGasto.MontoPagado < 0) detalleGasto.MontoPagado = 0;
                _detalleGastoRepository.Update(detalleGasto);

                var participanteDeudor = _participanteRepository.GetById(detalleGasto.ParticipanteId)
                    ?? throw new NotFoundException($"Participante {detalleGasto.ParticipanteId} no encontrado");
                participanteDeudor.SaldoTotal -= aplicacion.Monto;
                _participanteRepository.Update(participanteDeudor);

                destinatarioAnterior.SaldoTotal += aplicacion.Monto;
            }

            _participanteRepository.Update(destinatarioAnterior);
        }

        private static void ReemplazarDetalles(Pago pago, List<PagoDetalle> nuevos)
        {
            pago.DetallesPagados.Clear();
            foreach (var detalle in nuevos)
                pago.DetallesPagados.Add(detalle);
        }

        public async Task DeleteAsync(int id, int usuarioId, bool esAdmin, CancellationToken ct = default)
        {
            var pago = _pagoRepository.GetById(id)
                ?? throw new NotFoundException("Pago no encontrado");

            ValidarPermisoGestion(pago, usuarioId, esAdmin, "eliminarlo");
            ObtenerViajeActivo(pago.ViajeId);

            // Los pagos de un mismo grupo (una compensación o los tramos de una liquidación) se
            // eliminan juntos.
            var aEliminar = new List<Pago> { pago };
            if (pago.GrupoPagoId.HasValue)
                aEliminar.AddRange(_pagoRepository.GetByGrupoPagoId(pago.GrupoPagoId.Value)
                    .Where(p => p.Id != pago.Id && p.ViajeId == pago.ViajeId));

            // Todo el grupo se revierte y se borra junto, o no se toca nada.
            _unitOfWork.EjecutarEnTransaccion(() =>
            {
                foreach (var item in aEliminar)
                {
                    if (item.DetallesPagados.Count > 0)
                    {
                        var destinatario = _participanteRepository.GetById(item.DestinatarioId)
                            ?? throw new NotFoundException("Participante destinatario no encontrado");

                        RevertirDetallesGasto(item.DetallesPagados.ToList(), destinatario);
                    }

                    _pagoRepository.Delete(item.Id);
                }

                // Con todos sus tramos revertidos y borrados, la liquidación ya no representa nada.
                foreach (var liquidacionId in aEliminar.Select(p => p.LiquidacionId).OfType<int>().Distinct())
                    _liquidacionRepository.Delete(liquidacionId);
            });

            // Los archivos se borran recién con los pagos ya eliminados de la base: si algo
            // fallara antes, no queremos pagos que apunten a comprobantes inexistentes.
            // Un borrado fallido acá sólo deja un huérfano en el bucket privado.
            foreach (var key in aEliminar.Select(p => p.ComprobanteKey).Where(k => !string.IsNullOrEmpty(k)))
            {
                try { await _fileStorage.EliminarPorKeyAsync(key!, ContenedorComprobantes, CancellationToken.None); } catch { }
            }
        }

        // ─── Comprobante ──────────────────────────────────────────────────────────

        public async Task<PagoDto> SubirComprobanteAsync(
            int id, Stream contenido, long tamanio, int usuarioId, bool esAdmin, CancellationToken ct = default)
        {
            var pago = _pagoRepository.GetById(id)
                ?? throw new NotFoundException("Pago no encontrado");

            ValidarPermisoGestion(pago, usuarioId, esAdmin, "cargar su comprobante");
            ObtenerViajeActivo(pago.ViajeId);

            // El formato se deduce del contenido del archivo, no de la extensión ni del Content-Type.
            var extension = ValidadorImagen.ValidarComprobanteYObtenerExtension(
                contenido, tamanio, TamanioMaximoComprobanteBytes);

            var keyAnterior = pago.ComprobanteKey;
            var keyNueva = await _fileStorage.SubirPrivadoAsync(
                contenido, $"{Guid.NewGuid():N}{extension}",
                ValidadorImagen.ContentTypePara(extension), ContenedorComprobantes, ct);

            try
            {
                pago.ComprobanteKey = keyNueva;
                _pagoRepository.Update(pago);
            }
            catch
            {
                // La base no quedó actualizada: se descarta el archivo recién subido.
                try { await _fileStorage.EliminarPorKeyAsync(keyNueva, ContenedorComprobantes, CancellationToken.None); } catch { }
                throw;
            }

            if (!string.IsNullOrEmpty(keyAnterior))
            {
                try { await _fileStorage.EliminarPorKeyAsync(keyAnterior, ContenedorComprobantes, CancellationToken.None); } catch { }
            }

            return PagoDto.Create(pago);
        }

        // Cualquier participante del viaje (o un Admin) puede ver el comprobante de un pago.
        public string ObtenerUrlComprobante(int id, int usuarioId, bool esAdmin)
        {
            var pago = _pagoRepository.GetById(id)
                ?? throw new NotFoundException("Pago no encontrado");

            if (!esAdmin && _participanteRepository.GetByIds(usuarioId, pago.ViajeId) == null)
                throw new Domain.Exceptions.UnauthorizedAccessException("No pertenecés a este viaje.");

            if (string.IsNullOrEmpty(pago.ComprobanteKey))
                throw new NotFoundException("Este pago no tiene comprobante.");

            return _fileStorage.ObtenerUrlFirmada(pago.ComprobanteKey, ContenedorComprobantes, VigenciaUrlComprobante);
        }

        // Puede gestionar un pago (eliminarlo o cargar su comprobante) quien lo hizo (el remitente),
        // un organizador del viaje o un Admin. En los tramos de una liquidación cuenta quien hizo
        // la liquidación: en "Sofia le paga a Agustín", el tramo Carlos → Agustín también es de Sofia.
        private void ValidarPermisoGestion(Pago pago, int usuarioId, bool esAdmin, string accion)
        {
            if (esAdmin) return;

            var participante = _participanteRepository.GetByIds(usuarioId, pago.ViajeId)
                ?? throw new Domain.Exceptions.UnauthorizedAccessException("No pertenecés a este viaje.");

            var remitenteId = pago.Liquidacion?.RemitenteId ?? pago.RemitenteId;
            if (participante.EsOrganizador || participante.Id == remitenteId) return;

            throw new Domain.Exceptions.UnauthorizedAccessException(
                $"Solo quien hizo el pago, un organizador del viaje o un administrador puede {accion}.");
        }

        // Ver pagos: cualquier participante del viaje o un Admin.
        private void ValidarMiembroDelViaje(int viajeId, int usuarioId, bool esAdmin)
        {
            if (esAdmin) return;

            if (_participanteRepository.GetByIds(usuarioId, viajeId) == null)
                throw new Domain.Exceptions.UnauthorizedAccessException("No pertenecés a este viaje.");
        }

        // Registrar un pago: alguna de las dos partes (quien paga o quien recibe), un organizador
        // del viaje o un Admin. Se admite a quien recibe para que pueda anotar "me pagó" y para
        // las compensaciones, donde quien las carga es remitente de un pago y destinatario del otro.
        private void ValidarPermisoRegistro(int viajeId, int remitenteId, int destinatarioId, int usuarioId, bool esAdmin)
        {
            if (esAdmin) return;

            var participante = _participanteRepository.GetByIds(usuarioId, viajeId)
                ?? throw new Domain.Exceptions.UnauthorizedAccessException("No pertenecés a este viaje.");

            if (EsParteUOrganizador(participante, remitenteId, destinatarioId)) return;

            throw new Domain.Exceptions.UnauthorizedAccessException(
                "Solo podés registrar pagos en los que sos quien paga o quien recibe, salvo que seas organizador del viaje.");
        }

        private static bool EsParteUOrganizador(ParticipanteViaje participante, int remitenteId, int destinatarioId)
            => participante.EsOrganizador || participante.Id == remitenteId || participante.Id == destinatarioId;

        // Los pagos de un mismo grupo se eliminan juntos. Sin este control, alguien podría sumar
        // un pago propio a un grupo ajeno (los GrupoPagoId se ven en los GET) y, al borrarlo,
        // arrastrar los pagos de otros.
        private void ValidarGrupoPago(Guid? grupoPagoId, int viajeId, int usuarioId, bool esAdmin, int? pagoIdExcluido = null)
        {
            if (!grupoPagoId.HasValue) return;

            var existentes = _pagoRepository.GetByGrupoPagoId(grupoPagoId.Value)
                .Where(p => p.Id != pagoIdExcluido)
                .ToList();
            if (existentes.Count == 0) return; // Grupo nuevo.

            // Los tramos de una liquidación los arma el back: sumarle un pago la desarmaría.
            if (existentes.Any(p => p.LiquidacionId.HasValue))
                throw new BadRequestException("No se puede sumar un pago a una liquidación.");

            if (existentes.Any(p => p.ViajeId != viajeId))
                throw new BadRequestException("El grupo de pagos indicado pertenece a otro viaje.");

            if (esAdmin) return;

            var participante = _participanteRepository.GetByIds(usuarioId, viajeId)
                ?? throw new Domain.Exceptions.UnauthorizedAccessException("No pertenecés a este viaje.");

            if (existentes.Any(p => !EsParteUOrganizador(participante, p.RemitenteId, p.DestinatarioId)))
                throw new Domain.Exceptions.UnauthorizedAccessException(
                    "No podés sumar este pago a un grupo con pagos en los que no participás.");
        }

        // Editar: hay que poder gestionar el pago actual, y el pago resultante tiene que ser uno
        // que el usuario podría registrar. No se permite moverlo a otro viaje.
        private void ValidarEdicion(Pago existing, PagoBaseRequest request, int usuarioId, bool esAdmin)
        {
            // Editar un tramo suelto rompería la cadena: los intermedios quedarían con saldo distinto de cero.
            if (existing.LiquidacionId.HasValue)
                throw new BadRequestException("Este pago es parte de una liquidación: eliminala y volvé a registrarla.");

            ValidarPermisoGestion(existing, usuarioId, esAdmin, "editarlo");

            if (existing.ViajeId != request.ViajeId)
                throw new BadRequestException("No se puede mover un pago a otro viaje.");

            ValidarPermisoRegistro(request.ViajeId, request.ParticipanteId, request.DestinatarioId, usuarioId, esAdmin);

            if (request.GrupoPagoId.HasValue && request.GrupoPagoId != existing.GrupoPagoId)
                ValidarGrupoPago(request.GrupoPagoId, request.ViajeId, usuarioId, esAdmin, existing.Id);
        }

        // Un viaje finalizado es de solo lectura: no admite altas ni cambios de pagos.
        private Viaje ObtenerViajeActivo(int viajeId)
        {
            var viaje = _viajeRepository.GetById(viajeId)
                ?? throw new NotFoundException("Viaje no encontrado");

            if (viaje.Estado == "Finalizado")
                throw new BadRequestException("El viaje está finalizado. Reabrilo para registrar o modificar pagos.");

            return viaje;
        }

        public List<PagoDto> GetByViajeId(int viajeId, int usuarioId, bool esAdmin)
        {
            ValidarMiembroDelViaje(viajeId, usuarioId, esAdmin);

            List<Pago> pagos = _pagoRepository.GetByViajeId(viajeId);
            return PagoDto.CreateList(pagos);
        }

        public List<PagoDto> GetByParticipanteId(int participanteId, int usuarioId, bool esAdmin)
        {
            var participante = _participanteRepository.GetById(participanteId)
                ?? throw new NotFoundException("Participante no encontrado");

            ValidarMiembroDelViaje(participante.ViajeId, usuarioId, esAdmin);

            List<Pago> pagos = _pagoRepository.GetByParticipanteId(participanteId);
            return PagoDto.CreateList(pagos);
        }

        public List<SaldoDto> CalcularSaldosDelViaje(int viajeId)
        {
            var participantes = _participanteRepository.GetByViajeId(viajeId);
            var pagos = _pagoRepository.GetByViajeId(viajeId);

            // Como tu GastoRepository es Async, esperamos el resultado sincrónicamente acá para este flujo
            var gastos = _gastoRepository.GetByViajeId(viajeId);

            var resumenSaldos = new List<SaldoDto>();

            // Una liquidación cuenta como una sola transferencia de su remitente a su destinatario:
            // contar sus tramos les sumaría a los intermedios plata que nunca movieron.
            var movimientos = pagos.Where(pago => !pago.LiquidacionId.HasValue)
                .Select(pago => (pago.RemitenteId, pago.DestinatarioId, pago.Monto))
                .Concat(pagos.Where(pago => pago.Liquidacion != null)
                    .Select(pago => pago.Liquidacion!)
                    .DistinctBy(l => l.Id)
                    .Select(l => (l.RemitenteId, l.DestinatarioId, l.Monto)))
                .ToList();

            foreach (var p in participantes)
            {
                var saldo = new SaldoDto
                {
                    ParticipanteId = p.Id,
                    Nombre = p.Usuario?.Nombre ?? $"Participante {p.Id}",

                    // Suma lo que este participante pagó del bolsillo
                    TotalPagadoBolsillo = gastos.Where(g => g.ParticipanteId == p.Id).Sum(g => g.Monto),

                    // Suma lo que se cargó a su cuenta en los detalles de deudas
                    TotalConsumidoDebe = gastos.SelectMany(g => g.DetallesGasto)
                                               .Where(dg => dg.ParticipanteId == p.Id)
                                               .Sum(dg => dg.MontoDebe),

                    // Suma las transferencias directas que mandó
                    TransferenciasEnviadas = movimientos.Where(m => m.RemitenteId == p.Id).Sum(m => m.Monto),

                    // Suma las transferencias directas que recibió de otros deudores
                    TransferenciasRecibidas = movimientos.Where(m => m.DestinatarioId == p.Id).Sum(m => m.Monto)
                };

                resumenSaldos.Add(saldo);
            }

            return resumenSaldos;
        }

        // ─── Liquidación optimizada ("Quedar a mano") ─────────────────────────────────

        public LiquidacionPlanDto ObtenerPlanLiquidacion(int viajeId, int usuarioId, bool esAdmin)
        {
            var viaje = _viajeRepository.GetById(viajeId)
                ?? throw new NotFoundException("Viaje no encontrado");
            ValidarMiembroDelViaje(viajeId, usuarioId, esAdmin);

            var nombres = _participanteRepository.GetByViajeId(viajeId)
                .ToDictionary(p => p.Id, NombreDe);
            var capacidades = ArmarCapacidades(_gastoRepository.GetByViajeId(viajeId));
            var plan = CalculadoraLiquidacion.CalcularPlan(CalculadoraLiquidacion.SaldosNetos(capacidades), capacidades);

            return new LiquidacionPlanDto
            {
                ViajeId = viaje.Id,
                Moneda = viaje.Moneda,
                Transferencias = plan.Select(t => new TransferenciaSugeridaDto
                {
                    RemitenteId = t.RemitenteId,
                    RemitenteNombre = nombres.GetValueOrDefault(t.RemitenteId, $"Participante {t.RemitenteId}"),
                    DestinatarioId = t.DestinatarioId,
                    DestinatarioNombre = nombres.GetValueOrDefault(t.DestinatarioId, $"Participante {t.DestinatarioId}"),
                    Monto = t.Monto
                }).ToList()
            };
        }

        public LiquidacionDto RegistrarLiquidacion(int viajeId, LiquidacionRequest request, int usuarioId, bool esAdmin) =>
            _unitOfWork.EjecutarEnTransaccion(() => RegistrarLiquidacionSinTransaccion(viajeId, request, usuarioId, esAdmin));

        // "Sofia le paga a Agustín $100" se registra como Pagos comunes que siguen las deudas:
        // Sofia → Carlos (cancela lo que Sofia le debe a Carlos) y Carlos → Agustín (cancela lo
        // que Carlos le debe a Agustín). Cada tramo cumple la misma regla que cualquier pago
        // (el detalle es del remitente y el gasto lo pagó el destinatario), así que eliminarlo
        // con DeleteAsync revierte todo como siempre.
        private LiquidacionDto RegistrarLiquidacionSinTransaccion(int viajeId, LiquidacionRequest request, int usuarioId, bool esAdmin)
        {
            if (request.RemitenteId <= 0) throw new BadRequestException("El Remitente debe ser válido");
            if (request.DestinatarioId <= 0) throw new BadRequestException("El Destinatario debe ser válido");
            if (request.RemitenteId == request.DestinatarioId) throw new BadRequestException("Un participante no puede transferirse plata a sí mismo.");
            if (!request.Monto.HasValue || request.Monto.Value <= 0) throw new BadRequestException("El monto es requerido y debe ser mayor a 0");
            if (string.IsNullOrWhiteSpace(request.Metodo)) throw new BadRequestException("El método de pago es requerido");

            var monto = request.Monto.Value;
            var viaje = ObtenerViajeActivo(viajeId);
            ValidarPermisoRegistro(viajeId, request.RemitenteId, request.DestinatarioId, usuarioId, esAdmin);

            // Las mismas instancias (rastreadas por el contexto) se usan en todos los tramos, así
            // el saldo de un intermedio suma y resta sobre el mismo objeto.
            var participantes = _participanteRepository.GetByViajeId(viajeId).ToDictionary(p => p.Id);
            var remitente = participantes.GetValueOrDefault(request.RemitenteId)
                ?? _participanteRepository.GetById(request.RemitenteId)
                ?? throw new NotFoundException("Participante remitente no encontrado");
            var destinatario = participantes.GetValueOrDefault(request.DestinatarioId)
                ?? _participanteRepository.GetById(request.DestinatarioId)
                ?? throw new NotFoundException("Participante destinatario no encontrado");
            ValidarParticipantesDelViaje(remitente, destinatario, viajeId);

            var gastos = _gastoRepository.GetByViajeId(viajeId);
            var capacidades = ArmarCapacidades(gastos);
            var saldos = CalculadoraLiquidacion.SaldosNetos(capacidades);

            var deudaRemitente = -saldos.GetValueOrDefault(remitente.Id);
            if (monto > deudaRemitente)
                throw new BadRequestException(deudaRemitente > 0
                    ? $"{NombreDe(remitente)} debe {Pesos(deudaRemitente)} en total: no puede liquidar {Pesos(monto)}."
                    : $"{NombreDe(remitente)} no tiene deudas pendientes en el viaje.");

            var creditoDestinatario = saldos.GetValueOrDefault(destinatario.Id);
            if (monto > creditoDestinatario)
                throw new BadRequestException(creditoDestinatario > 0
                    ? $"{NombreDe(destinatario)} tiene {Pesos(creditoDestinatario)} para cobrar: no puede recibir {Pesos(monto)}."
                    : $"{NombreDe(destinatario)} no tiene nada para cobrar en el viaje.");

            var (posible, tramos) = CalculadoraLiquidacion.FlujoMaximo(capacidades, remitente.Id, destinatario.Id, monto);
            if (posible < monto)
            {
                var (maximo, _) = CalculadoraLiquidacion.FlujoMaximo(capacidades, remitente.Id, destinatario.Id, decimal.MaxValue);
                throw new BadRequestException(maximo > 0
                    ? $"No hay deudas que conecten a {NombreDe(remitente)} con {NombreDe(destinatario)} por ese monto (máximo posible: {Pesos(maximo)})."
                    : $"No hay deudas que conecten a {NombreDe(remitente)} con {NombreDe(destinatario)}.");
            }

            var liquidacion = new Liquidacion(viajeId, remitente.Id, destinatario.Id, monto, request.Metodo.Trim());
            _liquidacionRepository.Add(liquidacion);
            var grupoPagoId = Guid.NewGuid();
            var pagos = new List<Pago>();

            foreach (var tramo in tramos)
            {
                var deudor = participantes.GetValueOrDefault(tramo.RemitenteId)
                    ?? throw new NotFoundException($"Participante {tramo.RemitenteId} no encontrado");
                var acreedor = participantes.GetValueOrDefault(tramo.DestinatarioId)
                    ?? throw new NotFoundException($"Participante {tramo.DestinatarioId} no encontrado");

                // El tramo que sale del remitente es la plata que se movió de verdad: lleva el
                // método elegido. Los demás son movimientos de deuda entre intermedios.
                var metodo = deudor.Id == remitente.Id ? liquidacion.Metodo : MetodoTramoLiquidacion;
                var pago = new Pago(deudor.Id, acreedor.Id, viajeId, tramo.Monto, metodo)
                {
                    GrupoPagoId = grupoPagoId,
                    LiquidacionId = liquidacion.Id,
                    Liquidacion = liquidacion
                };
                pago.DetallesPagados = ActualizarDetallesGasto(
                    RepartirEnDetalles(gastos, deudor.Id, acreedor.Id, tramo.Monto), deudor, acreedor, viajeId);
                _pagoRepository.Add(pago);
                pagos.Add(pago);
            }

            NotificarLiquidacion(viaje, liquidacion, remitente, destinatario, pagos, participantes);
            NotificarSiQuedoSaldado(viaje.Id);

            return new LiquidacionDto
            {
                LiquidacionId = liquidacion.Id,
                GrupoPagoId = grupoPagoId,
                ViajeId = viajeId,
                RemitenteId = remitente.Id,
                DestinatarioId = destinatario.Id,
                Monto = monto,
                Metodo = liquidacion.Metodo,
                Fecha = liquidacion.Fecha,
                Tramos = PagoDto.CreateList(pagos)
            };
        }

        private static Dictionary<(int Deudor, int Acreedor), decimal> ArmarCapacidades(List<Gasto> gastos) =>
            CalculadoraLiquidacion.ArmarCapacidades(gastos.SelectMany(g => g.DetallesGasto
                .Select(d => (d.ParticipanteId, g.ParticipanteId, d.SaldoPendiente))));

        // Reparte el monto de un tramo entre las deudas pendientes de deudor con acreedor,
        // empezando por la más vieja.
        private static List<PagoDetalleGastoItem> RepartirEnDetalles(List<Gasto> gastos, int deudorId, int acreedorId, decimal monto)
        {
            var items = new List<PagoDetalleGastoItem>();
            var restante = monto;

            var pendientes = gastos.Where(g => g.ParticipanteId == acreedorId)
                .OrderBy(g => g.Fecha).ThenBy(g => g.Id)
                .SelectMany(g => g.DetallesGasto.Where(d => d.ParticipanteId == deudorId && d.SaldoPendiente > 0));

            foreach (var detalle in pendientes)
            {
                if (restante <= 0) break;
                var aplicado = Math.Min(restante, detalle.SaldoPendiente);
                items.Add(new PagoDetalleGastoItem { DetalleGastoId = detalle.Id, Monto = aplicado });
                restante -= aplicado;
            }

            if (restante > 0)
                throw new BadRequestException("Las deudas cambiaron mientras se registraba la liquidación. Volvé a calcularla.");

            return items;
        }

        private void NotificarLiquidacion(Viaje viaje, Liquidacion liquidacion, ParticipanteViaje remitente,
            ParticipanteViaje destinatario, List<Pago> pagos, Dictionary<int, ParticipanteViaje> participantes)
        {
            var nombreRemitente = NombreDe(remitente);
            var nombreDestinatario = NombreDe(destinatario);
            var monto = Pesos(liquidacion.Monto);

            _notificacionRepository.Add(new Notificacion(destinatario.UsuarioId,
                $"{nombreRemitente} registró que te pagó {monto} en el viaje {viaje.Nombre} para quedar a mano.", viaje.Id));
            _notificacionRepository.Add(new Notificacion(remitente.UsuarioId,
                $"Se registró tu pago de {monto} a {nombreDestinatario} en el viaje {viaje.Nombre} para quedar a mano.", viaje.Id));

            // A los intermedios les cambian las deudas aunque su saldo no se mueva.
            var intermedios = pagos.SelectMany(p => new[] { p.RemitenteId, p.DestinatarioId })
                .Where(id => id != remitente.Id && id != destinatario.Id)
                .Distinct();
            foreach (var id in intermedios)
            {
                if (!participantes.TryGetValue(id, out var intermedio)) continue;
                _notificacionRepository.Add(new Notificacion(intermedio.UsuarioId,
                    $"Con el pago de {nombreRemitente} a {nombreDestinatario} ({monto}) en el viaje {viaje.Nombre} " +
                    "se saldaron deudas tuyas y deudas con vos por el mismo monto. Tu saldo no cambia.", viaje.Id));
            }
        }

        // Si con este pago nadie quedó debiendo nada, se avisa a todo el grupo; a los
        // organizadores, además, que ya pueden finalizar el viaje. Todo pago salda una deuda
        // existente, así que llegar a cero acá siempre es el momento en que se saldó.
        private void NotificarSiQuedoSaldado(int viajeId)
        {
            var participantes = _participanteRepository.GetByViajeId(viajeId);
            if (participantes.Any(p => Math.Abs(p.SaldoTotal) >= 0.01m)) return;

            var viaje = _viajeRepository.GetById(viajeId);
            if (viaje == null) return;

            foreach (var participante in participantes)
            {
                var mensaje = participante.EsOrganizador
                    ? $"Todas las cuentas del viaje {viaje.Nombre} quedaron saldadas. Ya podés finalizarlo."
                    : $"Todas las cuentas del viaje {viaje.Nombre} quedaron saldadas.";
                _notificacionRepository.Add(new Notificacion(participante.UsuarioId, mensaje, viaje.Id));
            }
        }

        private static string NombreDe(ParticipanteViaje participante) =>
            participante.Usuario?.Nombre ?? $"Participante {participante.Id}";

        private static string Pesos(decimal monto) => $"${Math.Round(monto, 2):0.##}";

        private void ValidarPagoBase(PagoBaseRequest request)
        {
            if (request.ParticipanteId <= 0) throw new BadRequestException("El Remitente debe ser válido");
            if (request.DestinatarioId <= 0) throw new BadRequestException("El Destinatario debe ser válido");
            if (request.ParticipanteId == request.DestinatarioId) throw new BadRequestException("Un participante no puede transferirse plata a sí mismo.");
            if (request.ViajeId <= 0) throw new BadRequestException("ViajeId debe ser válido");
            if (!request.Monto.HasValue || request.Monto.Value <= 0) throw new BadRequestException("El monto es requerido y debe ser mayor a 0");
            if (string.IsNullOrEmpty(request.Metodo)) throw new BadRequestException("El método de pago es requerido");
        }

        private void ValidarParticipantesDelViaje(ParticipanteViaje remitente, ParticipanteViaje destinatario, int viajeId)
        {
            if (remitente.ViajeId != viajeId)
                throw new BadRequestException("El remitente no pertenece al viaje indicado");
            if (destinatario.ViajeId != viajeId)
                throw new BadRequestException("El destinatario no pertenece al viaje indicado");
            if (remitente.Estado != "Activo")
                throw new BadRequestException("El remitente no es un participante activo del viaje");
            if (destinatario.Estado != "Activo")
                throw new BadRequestException("El destinatario no es un participante activo del viaje");
        }

        private static void ValidarMontoDetalles(List<PagoDetalleGastoItem> detalles, decimal montoTotal)
        {
            var sumaDetalles = detalles.Sum(d => d.Monto);
            if (sumaDetalles != montoTotal)
                throw new BadRequestException(
                    $"La suma de los montos de los detalles ({sumaDetalles}) no coincide con el monto total del pago ({montoTotal})");
        }

        private void EnviarNotificacion(ParticipanteViaje remitente, ParticipanteViaje destinatario, Pago pago)
        {
            var usuario = _usuarioRepository.GetById(remitente.UsuarioId)
                ?? throw new NotFoundException($"Usuario del remitente no encontrado");
            var viaje = _viajeRepository.GetById(pago.ViajeId)
                ?? throw new NotFoundException("Viaje no encontrado al enviar notificación");
            var mensaje = $"Usuario {usuario.Nombre} cargó un pago de ${pago.Monto} en el viaje {viaje.Nombre}";
            _notificacionRepository.Add(new Notificacion(destinatario.UsuarioId, mensaje, viaje.Id));
        }
    }
}
