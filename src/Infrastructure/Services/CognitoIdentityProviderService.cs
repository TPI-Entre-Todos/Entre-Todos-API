using System.Text.RegularExpressions;

using Amazon.CognitoIdentityProvider;
using Amazon.CognitoIdentityProvider.Model;

using Application.Interfaces;

using Microsoft.Extensions.Configuration;

namespace Infrastructure.Services;

// Necesita los permisos cognito-idp:ListUsers, AdminDisableUser, AdminEnableUser y
// AdminDeleteUser sobre el User Pool (política IAM EntreTodosCognitoGestionUsuarios).
public class CognitoIdentityProviderService : IIdentityProviderService
{
    // El "sub" de Cognito es un UUID. Se valida antes de armar el filtro de ListUsers para que
    // un valor raro no pueda alterar la consulta.
    private static readonly Regex FormatoSub = new("^[A-Za-z0-9-]{1,64}$", RegexOptions.Compiled);

    private readonly IAmazonCognitoIdentityProvider _cognito;
    private readonly string _userPoolId;

    public CognitoIdentityProviderService(IAmazonCognitoIdentityProvider cognito, IConfiguration configuration)
    {
        _cognito = cognito;
        _userPoolId = configuration["Cognito:UserPoolId"]
            ?? throw new InvalidOperationException("Cognito:UserPoolId no está configurado.");
    }

    public async Task DeshabilitarAsync(string cognitoSub, CancellationToken cancellationToken = default)
    {
        var username = await BuscarUsernameAsync(cognitoSub, cancellationToken);
        if (username == null) return;

        try
        {
            await _cognito.AdminDisableUserAsync(new AdminDisableUserRequest
            {
                UserPoolId = _userPoolId,
                Username = username
            }, cancellationToken);
        }
        catch (UserNotFoundException) { }
    }

    public async Task HabilitarAsync(string cognitoSub, CancellationToken cancellationToken = default)
    {
        var username = await BuscarUsernameAsync(cognitoSub, cancellationToken);
        if (username == null) return;

        try
        {
            await _cognito.AdminEnableUserAsync(new AdminEnableUserRequest
            {
                UserPoolId = _userPoolId,
                Username = username
            }, cancellationToken);
        }
        catch (UserNotFoundException) { }
    }

    public async Task EliminarAsync(string cognitoSub, CancellationToken cancellationToken = default)
    {
        var username = await BuscarUsernameAsync(cognitoSub, cancellationToken);
        if (username == null) return;

        try
        {
            await _cognito.AdminDeleteUserAsync(new AdminDeleteUserRequest
            {
                UserPoolId = _userPoolId,
                Username = username
            }, cancellationToken);
        }
        catch (UserNotFoundException) { }
    }

    // Las operaciones Admin* piden el "username" de Cognito, que no siempre coincide con el sub:
    // en los usuarios de Google es "google_<id>". Por eso se lo busca por sub, que es el
    // identificador que guardamos. Si no aparece, la cuenta ya no existe en el pool.
    private async Task<string?> BuscarUsernameAsync(string cognitoSub, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(cognitoSub) || !FormatoSub.IsMatch(cognitoSub))
            throw new ArgumentException("El identificador de Cognito del usuario no es válido.");

        var respuesta = await _cognito.ListUsersAsync(new ListUsersRequest
        {
            UserPoolId = _userPoolId,
            Filter = $"sub = \"{cognitoSub}\"",
            Limit = 1
        }, cancellationToken);

        return respuesta.Users?.FirstOrDefault()?.Username;
    }
}
