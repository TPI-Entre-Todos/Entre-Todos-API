namespace Domain.Enums;

public enum EstadoUsuario
{
    Activo,

    // Lo aplica un Admin y sólo un Admin lo revierte. En Cognito el usuario queda deshabilitado.
    Suspendido,

    // Lo aplica un Admin o el propio usuario y no se revierte. En Cognito el usuario se borra y
    // acá se conserva el registro (con el email en null) para no romper el historial de los viajes.
    Eliminado
}
