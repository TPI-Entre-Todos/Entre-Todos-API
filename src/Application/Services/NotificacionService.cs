using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Application.Models;
using Domain.Entities;
using Domain.Enums;
using Domain.Exceptions;
using Domain.Interfaces;

namespace Application
{
    public class NotificacionService : INotificacionService
    {
        private const int LargoMaximoMensaje = 500;

        private readonly INotificacionRepository _notificacionRepository;
        private readonly IUsuarioRepository _usuarioRepository;
        private readonly IViajeRepository _viajeRepository;
        private readonly IParticipanteViajeRepository _participanteViajeRepository;

        public NotificacionService(
            INotificacionRepository notificacionRepository,
            IUsuarioRepository usuarioRepository,
            IViajeRepository viajeRepository,
            IParticipanteViajeRepository participanteViajeRepository)
        {
            _notificacionRepository = notificacionRepository;
            _usuarioRepository = usuarioRepository;
            _viajeRepository = viajeRepository;
            _participanteViajeRepository = participanteViajeRepository;
        }

        // Envío manual desde el panel de Admin (el controller restringe el rol).
        public NotificacionDto CrearNotificacion(NotificacionCreateDto dto, int adminId)
        {
            if (dto == null)
                throw new BadRequestException("Solicitud de notificación inválida.");

            var mensaje = dto.Mensaje?.Trim();
            if (string.IsNullOrEmpty(mensaje))
                throw new BadRequestException("El mensaje es obligatorio.");

            if (mensaje.Length > LargoMaximoMensaje)
                throw new BadRequestException($"El mensaje no puede superar los {LargoMaximoMensaje} caracteres.");

            // Sin este chequeo, un id inexistente llegaba a la base y la FK lo rechazaba con un 500.
            var destinatario = _usuarioRepository.GetById(dto.UsuarioId)
                ?? throw new NotFoundException("El usuario destinatario no existe.");

            // Una cuenta eliminada no vuelve, así que nadie leería la notificación. A una suspendida
            // sí se le puede escribir: la va a ver si un Admin la reactiva.
            if (destinatario.Estado == EstadoUsuario.Eliminado)
                throw new BadRequestException("No se pueden enviar notificaciones a una cuenta eliminada.");

            if (dto.ViajeId.HasValue)
                ValidarViajeDelDestinatario(dto.ViajeId.Value, destinatario.Id);

            var nueva = new Notificacion(destinatario.Id, mensaje, dto.ViajeId, adminId);

            var creada = _notificacionRepository.Add(nueva);

            return NotificacionDto.Create(creada);
        }

        public List<NotificacionDto> ObtenerPorUsuario(int usuarioId)
        {
            var lista = _notificacionRepository.GetByUsuarioId(usuarioId);
            return NotificacionDto.CreateList(lista);
        }

        // adminId null = las de todos los Admins.
        public List<NotificacionEnviadaDto> ObtenerEnviadas(int? adminId)
        {
            var lista = _notificacionRepository.GetEnviadasPorAdmin(adminId);
            return NotificacionEnviadaDto.CreateList(lista);
        }

        public void MarcarComoLeida(int id, int usuarioId)
        {
            var notificacion = _notificacionRepository.GetById(id);
            if (notificacion == null) throw new NotFoundException("Notificación no encontrada.");

            if (notificacion.UsuarioId != usuarioId)
                throw new Domain.Exceptions.UnauthorizedAccessException("No tienes permiso para marcar como leída esta notificación.");

            notificacion.Leida = true;
            _notificacionRepository.Update(notificacion);
        }

        // Si la notificación apunta a un viaje, el destinatario tiene que estar en él: si no,
        // el front lo mandaría a un viaje que no puede abrir.
        private void ValidarViajeDelDestinatario(int viajeId, int usuarioId)
        {
            _ = _viajeRepository.GetById(viajeId)
                ?? throw new NotFoundException("El viaje indicado no existe.");

            var participa = _participanteViajeRepository.GetByViajeId(viajeId)
                .Any(p => p.UsuarioId == usuarioId);

            if (!participa)
                throw new BadRequestException("El destinatario no participa del viaje indicado.");
        }
    }
}
