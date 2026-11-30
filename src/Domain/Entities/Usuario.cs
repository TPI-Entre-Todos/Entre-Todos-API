using Domain.Enums;
using System.Collections.Generic;
using System;

namespace Domain.Entities
{
    public class Usuario
    {
        public int Id { get; set; }
        public string Nombre { get; set; }

        // Null en las cuentas eliminadas: así quien vuelva a registrarse con ese email arranca
        // con una cuenta nueva en vez de quedar vinculado a la vieja.
        public string? Email { get; set; }

        /// <summary>
        /// Identificador estable del usuario en Cognito (claim "sub"). Único.
        /// Se conserva aun en cuentas eliminadas: es lo que permite reconocer y rechazar un token
        /// que todavía no venció, en vez de darle de alta una cuenta nueva.
        /// </summary>
        public string? CognitoSub { get; set; }

        public EstadoUsuario Estado { get; set; } = EstadoUsuario.Activo;

        /// <summary>Preparado para foto de perfil, fase 2.</summary>
        public string? AvatarUrl { get; set; }

        public DateTime FechaRegistro { get; set; }
        public Rol Rol { get; set; }
        public ICollection<ParticipanteViaje> ParticipantesViaje { get; set; } = new List<ParticipanteViaje>();

        public Usuario(string nombre, string email, string cognitoSub)
        {
            Nombre = nombre;
            Email = email;
            CognitoSub = cognitoSub;
            FechaRegistro = DateTime.UtcNow;
            Rol = Rol.User;
            Estado = EstadoUsuario.Activo;
        }

        public Usuario()
        {

        }
    }
}
