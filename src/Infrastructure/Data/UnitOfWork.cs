using Domain.Interfaces;

namespace Infrastructure.Data
{
    public class UnitOfWork : IUnitOfWork
    {
        private readonly ApplicationContext _context;

        public UnitOfWork(ApplicationContext context)
        {
            _context = context;
        }

        public T EjecutarEnTransaccion<T>(Func<T> operacion)
        {
            // Si un servicio con transacción llama a otro que también la pide, se suma a la
            // que ya está abierta: el commit lo hace la de afuera.
            if (_context.Database.CurrentTransaction != null)
                return operacion();

            using var transaccion = _context.Database.BeginTransaction();
            try
            {
                var resultado = operacion();
                transaccion.Commit();
                return resultado;
            }
            catch
            {
                transaccion.Rollback();
                // Las entidades en memoria conservan los valores que se habían modificado: se
                // descartan para que nada posterior en el mismo request vuelva a guardarlos.
                _context.ChangeTracker.Clear();
                throw;
            }
        }

        public void EjecutarEnTransaccion(Action operacion)
        {
            EjecutarEnTransaccion(() =>
            {
                operacion();
                return true;
            });
        }
    }
}
