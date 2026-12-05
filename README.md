# EntreTodos API

[![.NET](https://img.shields.io/badge/.NET-10.0-blue)](https://dotnet.microsoft.com/)
[![EF Core](https://img.shields.io/badge/EF%20Core-10.0.7-6E1F7A)](https://learn.microsoft.com/ef/core/)
[![MySQL](https://img.shields.io/badge/MySQL-Pomelo%20EF%20Core-4479A1)](https://github.com/PomeloFoundation/Pomelo.EntityFrameworkCore.MySql)
[![AWS](https://img.shields.io/badge/AWS-Deployment-FF9900)](https://aws.amazon.com/)

API REST para la gestión de gastos compartidos en viajes grupales, desarrollada en .NET con una arquitectura en capas inspirada en Clean Architecture. El proyecto fue adaptado para usar MySQL como motor de persistencia y se encuentra preparado para su despliegue en entornos de AWS.

## Descripción del proyecto

EntreTodos API permite a los usuarios:

- crear y administrar viajes;
- invitar participantes;
- registrar gastos compartidos;
- dividir gastos con distintos tipos de reglas;
- registrar pagos entre participantes;
- gestionar notificaciones básicas;
- autenticarse mediante AWS Cognito.

## Arquitectura

La solución sigue una estructura orientada a capas con responsabilidades separadas:

```mermaid
flowchart LR
    A[Controllers / API] --> B[Application Services]
    B --> C[Domain Entities + Interfaces + Exceptions]
    B --> D[Infrastructure]
    D --> E[(MySQL)]
```

Esta estructura facilita la separación entre lógica de negocio, acceso a datos y exposición HTTP, lo que mejora el mantenimiento y la evolución del sistema.

## Tecnologías utilizadas

| Tecnología | Versión | Uso |
|---|---:|---|
| .NET | 10.0 | Runtime de la API |
| ASP.NET Core Web API | 10.0 | Exposición de endpoints REST |
| Entity Framework Core | 10.0.7 | ORM y manejo de datos |
| Pomelo EF Core MySql | 9.0.0 | Proveedor de EF Core para MySQL |
| MySQL | 8.x | Base de datos de producción y desarrollo |
| AWS Cognito | — | Proveedor de identidad (login y registro) |
| JWT Bearer | 8.18.0 | Validación de los tokens emitidos por Cognito |
| Swagger / OpenAPI | 10.1.7 | Documentación interactiva |

## Estructura del proyecto

```text
src/
├── Application/
│   ├── Interfaces/
│   ├── Models/
│   └── Services/
├── Domain/
│   ├── Entities/
│   ├── Enums/
│   ├── Exceptions/
│   └── Interfaces/
├── Infrastructure/
│   ├── Data/
│   └── Services/
└── Web/
    ├── Controllers/
    ├── Middlewares/
    └── Program.cs
```

## Patrones y decisiones de diseño

- Repository Pattern: encapsula el acceso a datos y evita acoplar la lógica de negocio al contexto de EF Core. Además, se implementa mediante un repositorio genérico que centraliza las operaciones comunes de lectura, escritura y consulta, facilitando la reutilización y manteniendo una estructura más consistente en la capa de infraestructura.
- Dependency Injection: los servicios y repositorios se resuelven desde el contenedor de ASP.NET Core.
- Middleware global de excepciones: centraliza el manejo de errores y devuelve respuestas HTTP consistentes.
- DTOs y modelos de request/response: separan la capa de presentación del dominio interno.
- Autenticación delegada en AWS Cognito: el login lo resuelve el frontend contra el User Pool y la API se limita a validar la firma del `id_token` contra el JWKS. La API no recibe contraseñas ni consulta el SDK de AWS.
- Rol propio del dominio: la autorización no se apoya en los grupos de Cognito sino en la columna `Rol` de la tabla `Usuarios`, de modo que un cambio de rol tiene efecto inmediato sin esperar a que el usuario renueve su token.
- Alta automática de usuarios (JIT provisioning): la primera vez que llega un token válido de alguien que todavía no está en la base, se le crea el registro local.

## Requisitos previos

- .NET SDK 10.0.400 o superior. Con VS Code, la extensión de C# no carga los proyectos con un SDK anterior (por ejemplo 10.0.201) y muestra "Instalación del SDK de .NET" en el Médico de C#. Se verifica con `dotnet --list-sdks`.
- MySQL 8.x corriendo en `localhost:3306`. La base `EntreTodosDB` no hace falta crearla: la crean las migraciones al arrancar.
- AWS CLI, para cargar las credenciales de AWS (paso 4).
- Visual Studio 2022 o VS Code con C# Dev Kit

## Instalación y configuración

### 1. Clonar el repositorio

```bash
git clone <url-del-repositorio>
cd Entre-Todos-API
```

### 2. Restaurar paquetes

```bash
dotnet restore
```

### 3. Configurar la cadena de conexión

La cadena de conexión **no está versionada**, porque contiene la contraseña de la base. Cada integrante define la suya como variable de entorno de usuario:

| Variable | Valor |
|---|---|
| `ConnectionStrings__DefaultConnection` | `server=localhost;port=3306;database=EntreTodosDB;user=root;password=TU_PASSWORD;` |

El doble guion bajo (`__`) es el separador de jerarquía que usa .NET para representar `ConnectionStrings:DefaultConnection` en una variable de entorno.

En Windows se puede cargar desde *Editar las variables de entorno del sistema → Variables de usuario*, o por PowerShell:

```powershell
[Environment]::SetEnvironmentVariable("ConnectionStrings__DefaultConnection", "server=localhost;port=3306;database=EntreTodosDB;user=root;password=TU_PASSWORD;", "User")
```

Hay que **reiniciar la terminal y el IDE** para que tomen la variable. Si falta, la API no arranca y muestra `Connection string 'DefaultConnection' no encontrada`.

### 4. Confiar el certificado de desarrollo

La API escucha en HTTPS (`https://localhost:7248`). Sin este paso el navegador bloquea las llamadas del frontend:

```bash
dotnet dev-certs https --trust
```

### 5. Ejecutar la API

```bash
dotnet run --project src/Web/Web.csproj
```

Queda disponible en `https://localhost:7248`, con Swagger en `/swagger/index.html`. Las migraciones pendientes se aplican solas al arrancar.

> **Importante para el frontend:** hay que apuntar a `https://localhost:7248`, no a `http://localhost:5101`. En desarrollo está activa la redirección a HTTPS, y el preflight de CORS (`OPTIONS`) sobre HTTP devuelve un `307` sin headers de CORS. Como los navegadores no siguen redirecciones en el preflight, la llamada falla con `Failed to fetch` sin llegar a la API.

## Autenticación

El login y el registro los resuelve **AWS Cognito** desde el frontend; la API no expone endpoints para eso. El frontend obtiene un `id_token` y lo envía en cada request:

```http
Authorization: Bearer <id_token>
```

Puntos a tener en cuenta al integrar un cliente:

- Hay que enviar el **`id_token`**, no el `access_token`. La API rechaza el segundo con un `401`, porque no incluye los claims `email` ni `name` que usa el alta automática de usuarios.
- Los orígenes habilitados para CORS se configuran en `Cors:AllowedOrigins`. En desarrollo ya viene cargado `http://localhost:5173`.
- La configuración del User Pool (`Cognito:Region`, `Cognito:UserPoolId`, `Cognito:ClientId`) sí está versionada: no son valores secretos, viajan igual en el bundle del frontend.

## Endpoints principales

Todos los endpoints requieren un `id_token` válido. Los marcados como *(Admin)* exigen además el rol correspondiente.

### Usuarios

- `GET /api/usuario/me` — perfil del usuario autenticado; lo crea si es la primera vez
- `GET /api/usuario` *(Admin)*
- `GET /api/usuario/{id}` *(Admin)*
- `PUT /api/usuario/{id}` — sólo el nombre; Admin, o el propio usuario
- `PATCH /api/usuario/{id}/rol` *(Admin)*
- `PATCH /api/usuario/{id}/suspender` *(Admin)*
- `PATCH /api/usuario/{id}/reactivar` *(Admin)*
- `DELETE /api/usuario/{id}` — Admin, o el propio usuario

#### Estados de la cuenta

| Estado | Quién lo aplica | En Cognito | Reversible |
|---|---|---|---|
| `Activo` | — | Habilitado | — |
| `Suspendido` | Admin | Deshabilitado (`AdminDisableUser`) | Sí, sólo un Admin |
| `Eliminado` | Admin o el propio usuario | Borrado (`AdminDeleteUser`) | No |

- Una cuenta suspendida o eliminada recibe `401` en cualquier request, aunque su token todavía no haya vencido.
- Al eliminar, el registro se conserva para no romper el historial de los viajes: queda el nombre y se borran el email y el avatar. Quien vuelva a registrarse con ese email arranca con una cuenta nueva.
- Reglas: no se puede suspender ni eliminar al único organizador de un viaje activo ni al último Admin activo. Para eliminar, además, el saldo tiene que estar en cero en los viajes activos.
- Las cuentas suspendidas o eliminadas no se pueden sumar a gastos nuevos ni ser invitadas; los pagos para saldar deudas pendientes sí se permiten.
- El usuario IAM de la API necesita la política `EntreTodosCognitoGestionUsuarios` (`cognito-idp:ListUsers`, `AdminDisableUser`, `AdminEnableUser` y `AdminDeleteUser` sobre el User Pool).

### Viajes

- `POST /api/viaje`
- `GET /api/viaje`
- `GET /api/viaje/{id}`
- `DELETE /api/viaje/{id}`

### Gastos

- `POST /api/gasto/igualitario`
- `POST /api/gasto/porcentaje`
- `POST /api/gasto/personalizado`
- `GET /api/gasto`
- `GET /api/gasto/{id}`
- `GET /api/gasto/viaje/{viajeId}`
- `PUT /api/gasto/{id}/igualitario`
- `PUT /api/gasto/{id}/porcentaje`
- `PUT /api/gasto/{id}/personalizado`
- `POST /api/gasto/{id}/comprobante` — `multipart/form-data`, campo `archivo`
- `DELETE /api/gasto/{id}`

### Pagos

- `POST /api/pago/simple` — quien paga, quien recibe, un organizador del viaje o Admin
- `POST /api/pago/multiple` — ídem
- `GET /api/pago` *(Admin)*
- `GET /api/pago/{id}` — cualquier participante del viaje o Admin
- `GET /api/pago/viaje/{viajeId}` — cualquier participante del viaje o Admin
- `GET /api/pago/participante/{participanteId}` — cualquier participante del viaje o Admin
- `PUT /api/pago/simple/{id}` — el remitente, un organizador del viaje o Admin; no se puede mover a otro viaje
- `PUT /api/pago/multiple/{id}` — ídem
- `POST /api/pago/{id}/comprobante` — `multipart/form-data`, campo `archivo`; el remitente, un organizador del viaje o Admin
- `GET /api/pago/{id}/comprobante` — URL firmada (15 minutos); cualquier participante del viaje o Admin
- `DELETE /api/pago/{id}` — el remitente, un organizador del viaje o Admin

### Notificaciones

- `GET /api/notificacion` — las del usuario autenticado, de la más nueva a la más vieja
- `PUT /api/notificacion/{id}/leer` — sólo el destinatario
- `POST /api/notificacion` *(Admin)* — `{ usuarioId, mensaje, viajeId? }`; mensaje de hasta 500 caracteres, no a cuentas eliminadas, y si trae `viajeId` el destinatario tiene que participar del viaje
- `GET /api/notificacion/enviadas` *(Admin)* — historial de las mandadas a mano; `?soloMias=true` para ver sólo las propias
- `GET /api/notificacion/usuario/{usuarioId}` *(Admin)*

Las notificaciones automáticas (gasto nuevo o editado, pago cargado) traen el `viajeId` del viaje al que se refieren.

### Fechas

Los momentos que genera la API (`fecha` de notificaciones y pagos, `fechaRegistro`, `fechaIngreso`, `fechaCreacion` del viaje y de la invitación, `fechaRespuesta`) se guardan en UTC y salen con `Z` (`2026-11-30T21:20:00Z`): el front los tiene que pasar a hora local. Los días que elige el usuario (inicio y fin del viaje, fecha del gasto, vencimiento de la invitación) no tienen zona.

### Comprobantes

Los comprobantes de gastos y de pagos se guardan en buckets S3 privados y se validan por su contenido real: se aceptan JPEG, PNG, WebP y PDF de hasta 5 MB. La API nunca expone el bucket: devuelve URLs firmadas que vencen a los 15 minutos. Los buckets se configuran en `S3:Buckets` (`comprobantes` para gastos y `pagos` para pagos).

## Despliegue en AWS

El despliegue a Elastic Beanstalk está automatizado con GitHub Actions (`.github/workflows/deploy.yml`) y se dispara con cada push a `main`.

Los valores sensibles y los que dependen del entorno se cargan como *environment properties* de Elastic Beanstalk, nunca en el repositorio:

| Variable | Contenido |
|---|---|
| `ConnectionStrings__DefaultConnection` | Cadena de conexión a la base de producción |
| `Brevo__ApiKey` | API key del servicio de mails |
| `Cors__AllowedOrigins__0` | Origen del frontend productivo |
| `ASPNETCORE_ENVIRONMENT` | `Production` |

El índice numérico de `Cors__AllowedOrigins__0` corresponde a la posición dentro del arreglo; si hiciera falta habilitar más de un origen, se agregan `__1`, `__2`, etc.

## Estado del proyecto

Actualmente la API cuenta con:

- arquitectura en capas;
- autenticación delegada en AWS Cognito;
- manejo centralizado de excepciones;
- persistencia con EF Core y MySQL;
- despliegue orientado a entornos de producción.
- CI/CD con GitHub Action

## Mejoras futuras

- agregar pruebas unitarias e de integración;
- incorporar Docker;
- mejorar la cobertura de validaciones y reglas de negocio;
- ampliar la observabilidad en producción.

## Integrantes

- Agustín Reymundez
- Tobías Anfuso
- Felipe Sbuttoni
