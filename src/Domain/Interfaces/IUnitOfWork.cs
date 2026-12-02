using System;

namespace Domain.Interfaces
{
    /// <summary>
    /// Agrupa varias escrituras en una sola transacción de base de datos: o se guardan todas
    /// o no se guarda ninguna. Los repositorios siguen llamando a SaveChanges por su cuenta;
    /// dentro de la transacción esos guardados quedan pendientes hasta el commit.
    /// </summary>
    public interface IUnitOfWork
    {
        T EjecutarEnTransaccion<T>(Func<T> operacion);
        void EjecutarEnTransaccion(Action operacion);
    }
}
