using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Application.Models;
using Domain.Entities;
using Domain.Exceptions;
using Domain.Interfaces;
using Application.Interfaces;
using Application.Models.Requests;

namespace Application.Services
{
    public class ParticipanteViajeService : IParticipanteViajeService
    {
        private readonly IParticipanteViajeRepository _repository;
        private readonly IViajeRepository _viajeRepository;
        private readonly INotificacionRepository _notificacionRepository;

        public ParticipanteViajeService(
            IParticipanteViajeRepository repository,
            IViajeRepository viajeRepository,
            INotificacionRepository notificacionRepository)
        {
            _repository = repository;
            _viajeRepository = viajeRepository;
            _notificacionRepository = notificacionRepository;
        }

        // 1. ALTA: Registrar o invitar participante al viaje
        public ParticipanteViajeDto RegistrarParticipante(ParticipanteViajeCreateRequest dto)
        {
            ValidarSolicitud(dto);

            var existe = _repository.GetByIds(dto.UsuarioId, dto.ViajeId);
            if (existe != null)
                throw new BadRequestException("El usuario ya se encuentra registrado o invitado.");

            var nuevo = new ParticipanteViaje(dto.UsuarioId, dto.ViajeId, dto.EsOrganizador);
            var creado = _repository.Add(nuevo);

            return ParticipanteViajeDto.Create(creado);
        }

        // 2. CONSULTA: Obtener por Viaje
        public List<ParticipanteViajeDto> ObtenerPorViaje(int viajeId, int usuarioId)
        {
            if (viajeId <= 0)
                throw new BadRequestException("Id de viaje inválido.");

            if (usuarioId <= 0)
                throw new UnauthorizedException("Usuario no autenticado.");

            var miembro = _repository.GetByIds(usuarioId, viajeId);
            if (miembro == null) throw new Domain.Exceptions.UnauthorizedAccessException("No estás registrado en este viaje.");

            var lista = _repository.GetByViajeId(viajeId);
            return ParticipanteViajeDto.CreateList(lista);
        }

        public List<ParticipanteViajeDto> ObtenerPorViajeAdmin(int viajeId)
        {
            if (viajeId <= 0)
                throw new BadRequestException("Id de viaje inválido.");

            var lista = _repository.GetByViajeId(viajeId);
            return ParticipanteViajeDto.CreateList(lista);
        }

        // CONSULTA: Obtener todos los participantes
        public List<ParticipanteViajeDto> ObtenerTodos(int usuarioId, bool esAdmin)
        {
            if (!esAdmin && usuarioId <= 0)
                throw new UnauthorizedException("Usuario no autenticado.");

            List<ParticipanteViaje> lista;
            if (esAdmin)
                lista = _repository.ObtenerTodos();
            else
                lista = _repository.GetByUsuarioId(usuarioId);

            return ParticipanteViajeDto.CreateList(lista);
        }

        // CAMBIAR ESTADO DE ORGANIZADOR
        public ParticipanteViajeDto CambiarEsOrganizador(int id, bool esOrganizador, int usuarioId, bool esAdmin)
        {
            var participante = _repository.GetById(id);
            if (participante == null) throw new NotFoundException("Participante no encontrado.");

            if (!esAdmin)
            {
                var organizadorDelViaje = _repository.GetByIds(usuarioId, participante.ViajeId);
                if (organizadorDelViaje == null || !organizadorDelViaje.EsOrganizador)
                    throw new UnauthorizedException("Solo administradores y organizadores del viaje pueden cambiar este estado.");
            }

            if (participante.EsOrganizador == esOrganizador)
                throw new BadRequestException($"El participante ya tiene asignado el estado de organizador: {esOrganizador}.");

            // Un viaje siempre debe tener al menos un organizador.
            if (!esOrganizador && EsElUnicoOrganizador(participante))
                throw new BadRequestException(MensajeUnicoOrganizador);

            participante.EsOrganizador = esOrganizador;
            var actualizado = _repository.Update(participante);
            return ParticipanteViajeDto.Create(actualizado);
        }

        // 4. BAJA: Eliminar participante
        public void EliminarParticipante(int id, int usuarioAutenticadoId, bool esAdmin)
        {
            if (id <= 0)
                throw new BadRequestException("Id de participante inválido.");

            var participante = _repository.GetById(id);
            if (participante == null)
                throw new NotFoundException("Participante no encontrado.");

            // Puede dar de baja un Admin, un organizador de ese viaje, o el propio
            // participante (salir del viaje).
            if (!esAdmin && participante.UsuarioId != usuarioAutenticadoId)
            {
                var solicitante = _repository.GetByIds(usuarioAutenticadoId, participante.ViajeId);
                if (solicitante == null || !solicitante.EsOrganizador)
                    throw new Domain.Exceptions.UnauthorizedAccessException(
                        "Sólo el organizador del viaje puede quitar participantes.");
            }

            if (EsElUnicoOrganizador(participante))
                throw new BadRequestException(MensajeUnicoOrganizador);

            if (participante.SaldoTotal != 0)
                throw new BadRequestException("No se puede eliminar un participante con saldos pendientes.");

            // Saldo en cero no alcanza: si ya pagó todo, sus gastos, su parte en cada gasto y sus
            // pagos siguen apuntándolo. Borrarlo descuadraría los totales de los demás, así que
            // sólo se puede quitar a quien no tiene ningún movimiento (p. ej. si se sumó por error).
            if (_repository.TieneMovimientos(participante.Id))
                throw new BadRequestException(
                    "No se puede quitar a este participante porque ya tiene gastos o pagos registrados en el viaje.");

            // Se leen antes de borrar para tener los nombres.
            var participantes = _repository.GetByViajeId(participante.ViajeId);
            var viaje = _viajeRepository.GetById(participante.ViajeId);

            _repository.Delete(id);

            if (viaje != null)
                NotificarBaja(participante, participantes, viaje, usuarioAutenticadoId);
        }

        // Si salió por su cuenta, se avisa al resto del grupo. Si lo quitaron, se le avisa a él
        // (sin viaje asociado, porque ya no lo puede abrir) y también al resto.
        private void NotificarBaja(ParticipanteViaje baja, List<ParticipanteViaje> participantes, Viaje viaje, int usuarioAutenticadoId)
        {
            string NombreDe(int usuarioId, string porDefecto) =>
                participantes.FirstOrDefault(p => p.UsuarioId == usuarioId)?.Usuario?.Nombre ?? porDefecto;

            var nombreBaja = NombreDe(baja.UsuarioId, "Un participante");
            var salioSolo = baja.UsuarioId == usuarioAutenticadoId;

            string mensajeGrupo;
            if (salioSolo)
            {
                mensajeGrupo = $"{nombreBaja} salió del viaje {viaje.Nombre}.";
            }
            else
            {
                var quien = NombreDe(usuarioAutenticadoId, "Un administrador");
                _notificacionRepository.Add(new Notificacion(baja.UsuarioId,
                    $"{quien} te quitó del viaje {viaje.Nombre}."));
                mensajeGrupo = $"{quien} quitó a {nombreBaja} del viaje {viaje.Nombre}.";
            }

            foreach (var participante in participantes)
            {
                if (participante.Id == baja.Id || participante.UsuarioId == usuarioAutenticadoId) continue;
                _notificacionRepository.Add(new Notificacion(participante.UsuarioId, mensajeGrupo, viaje.Id));
            }
        }

        private const string MensajeUnicoOrganizador =
            "Sos el único organizador del viaje. Asigná a otro participante como organizador antes de salir o dejar de serlo.";

        private bool EsElUnicoOrganizador(ParticipanteViaje participante)
        {
            if (!participante.EsOrganizador)
                return false;

            return !_repository.GetByViajeId(participante.ViajeId)
                .Any(p => p.Id != participante.Id && p.EsOrganizador);
        }

        private static void ValidarSolicitud(ParticipanteViajeCreateRequest dto)
        {
            if (dto == null)
                throw new BadRequestException("Solicitud de participante inválida.");

            if (dto.UsuarioId <= 0)
                throw new BadRequestException("UsuarioId inválido.");

            if (dto.ViajeId <= 0)
                throw new BadRequestException("ViajeId inválido.");
        }
    }
}
