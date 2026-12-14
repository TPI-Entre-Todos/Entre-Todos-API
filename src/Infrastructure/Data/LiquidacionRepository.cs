using Domain.Entities;
using Domain.Interfaces;

namespace Infrastructure.Data;

public class LiquidacionRepository : GenericRepository<Liquidacion>, ILiquidacionRepository
{
    public LiquidacionRepository(ApplicationContext context) : base(context)
    {
    }
}
