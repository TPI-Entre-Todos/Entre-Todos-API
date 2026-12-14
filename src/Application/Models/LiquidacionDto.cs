using Domain.Entities;

namespace Application.Models;

// GET api/Pago/viaje/{viajeId}/liquidacion: el plan con la menor cantidad de transferencias.
public class LiquidacionPlanDto
{
    public int ViajeId { get; set; }
    public string Moneda { get; set; } = string.Empty;
    public List<TransferenciaSugeridaDto> Transferencias { get; set; } = [];
}

public class TransferenciaSugeridaDto
{
    public int RemitenteId { get; set; }
    public string RemitenteNombre { get; set; } = string.Empty;
    public int DestinatarioId { get; set; }
    public string DestinatarioNombre { get; set; } = string.Empty;
    public decimal Monto { get; set; }
}

// POST api/Pago/viaje/{viajeId}/liquidacion: la operación registrada y sus tramos.
public class LiquidacionDto
{
    public int LiquidacionId { get; set; }
    public Guid GrupoPagoId { get; set; }
    public int ViajeId { get; set; }
    public int RemitenteId { get; set; }
    public int DestinatarioId { get; set; }
    public decimal Monto { get; set; }
    public string Metodo { get; set; } = string.Empty;
    public DateTime Fecha { get; set; }
    // Los Pagos que la componen. El primero sale del remitente y lleva el método real; los
    // tramos entre intermedios llevan el método "Liquidación".
    public List<PagoDto> Tramos { get; set; } = [];
}

// Resumen que viaja dentro de cada PagoDto que es tramo de una liquidación, para que el front
// pueda mostrar "Sofia le pagó a Agustín $100" agrupando por LiquidacionId.
public class LiquidacionResumenDto
{
    public int Id { get; set; }
    public int RemitenteId { get; set; }
    public int DestinatarioId { get; set; }
    public decimal Monto { get; set; }
    public string Metodo { get; set; } = string.Empty;
    public DateTime Fecha { get; set; }

    public static LiquidacionResumenDto? Create(Liquidacion? liquidacion) =>
        liquidacion == null ? null : new LiquidacionResumenDto
        {
            Id = liquidacion.Id,
            RemitenteId = liquidacion.RemitenteId,
            DestinatarioId = liquidacion.DestinatarioId,
            Monto = liquidacion.Monto,
            Metodo = liquidacion.Metodo,
            Fecha = liquidacion.Fecha
        };
}
