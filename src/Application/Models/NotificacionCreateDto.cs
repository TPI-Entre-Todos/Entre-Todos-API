namespace Application.Models
{
    public class NotificacionCreateDto
    {
        public int UsuarioId { get; set; }
        public string Mensaje { get; set; }

        // Opcional: viaje al que se refiere. El destinatario tiene que participar de él.
        public int? ViajeId { get; set; }
    }
}
