namespace Application.Interfaces
{
    /// <summary>
    /// Operaciones de administración sobre las cuentas del proveedor de identidad (Cognito).
    /// Todas reciben el "sub" que guardamos en Usuario.CognitoSub y son idempotentes: si la
    /// cuenta ya no existe en el proveedor, no fallan, así una operación a medias se puede reintentar.
    /// </summary>
    public interface IIdentityProviderService
    {
        /// <summary>Impide que el usuario inicie sesión y revoca sus tokens de Cognito.</summary>
        Task DeshabilitarAsync(string cognitoSub, CancellationToken cancellationToken = default);

        /// <summary>Vuelve a permitir que el usuario inicie sesión.</summary>
        Task HabilitarAsync(string cognitoSub, CancellationToken cancellationToken = default);

        /// <summary>Borra la cuenta del proveedor. No se puede deshacer.</summary>
        Task EliminarAsync(string cognitoSub, CancellationToken cancellationToken = default);
    }
}
