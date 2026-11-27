using System;
using System.Collections.Generic;
using Domain.Entities;

namespace Application.Models
{
    public class ParticipanteViajeDto
    {
        public int Id { get; set; }
        public int UsuarioId { get; set; }
        public string NombreUsuario { get; set; } = string.Empty;
        public string? AvatarUrl { get; set; }
        public int ViajeId { get; set; }
        public bool EsOrganizador { get; set; }
        public decimal SaldoTotal { get; set; }
        public DateTime FechaIngreso { get; set; }
        public string Estado { get; set; } = string.Empty;

        // Estado de la cuenta del usuario: "Activo", "Suspendido" o "Eliminado". El front arma
        // con esto el texto que ven los demás ("cuenta suspendida", "usuario eliminado").
        public string EstadoUsuario { get; set; } = nameof(Domain.Enums.EstadoUsuario.Activo);

        public static ParticipanteViajeDto Create(ParticipanteViaje entity)
        {
            return new ParticipanteViajeDto
            {
                Id = entity.Id,
                UsuarioId = entity.UsuarioId,
                NombreUsuario = entity.Usuario?.Nombre ?? string.Empty,
                AvatarUrl = entity.Usuario?.AvatarUrl,
                ViajeId = entity.ViajeId,
                EsOrganizador = entity.EsOrganizador,
                SaldoTotal = entity.SaldoTotal,
                FechaIngreso = entity.FechaIngreso,
                Estado = entity.Estado,
                EstadoUsuario = (entity.Usuario?.Estado ?? Domain.Enums.EstadoUsuario.Activo).ToString(),
            };
        }

        public static List<ParticipanteViajeDto> CreateList(List<ParticipanteViaje> participantes)
        {
            var list = new List<ParticipanteViajeDto>();
            foreach (var p in participantes)
            {
                list.Add(Create(p));
            }
            return list;
        }
    }
}