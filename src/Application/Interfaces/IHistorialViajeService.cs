using Application.Models;

namespace Application.Interfaces
{
    public interface IHistorialViajeService
    {
        /// <summary>
        /// Devuelve la línea de tiempo del viaje. Sólo pueden verla sus participantes o un Admin.
        /// </summary>
        HistorialViajeDto ObtenerHistorial(int viajeId, int usuarioAutenticadoId, bool esAdmin);
    }
}
