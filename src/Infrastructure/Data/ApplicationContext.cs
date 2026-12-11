using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Domain.Enums;

namespace Infrastructure.Data
{
    public class ApplicationContext : DbContext
    {
        public DbSet<Invitacion> Invitaciones { get; set; }
        public DbSet<Viaje> Viajes { get; set; }
        public DbSet<Usuario> Usuarios { get; set; }
        public DbSet<ParticipanteViaje> ParticipantesViaje { get; set; }
        public DbSet<Pago> Pagos { get; set; }
        public DbSet<Gasto> Gastos { get; set; }
        public DbSet<Notificacion> Notificaciones { get; set; }
        public DbSet<DetalleGasto> DetallesGasto { get; set; }
        public DbSet<Liquidacion> Liquidaciones { get; set; }

        public ApplicationContext(DbContextOptions<ApplicationContext> options)
            : base(options)
        {
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // Identidad federada: el "sub" de Cognito es la clave estable del usuario.
            // Índice único para garantizar que un mismo usuario de Cognito no se duplique en la base.
            modelBuilder.Entity<Usuario>(usuario =>
            {
                usuario.Property(u => u.CognitoSub).HasMaxLength(64);
                usuario.HasIndex(u => u.CognitoSub).IsUnique();
                usuario.Property(u => u.AvatarUrl).HasMaxLength(500);
            });

            // Es una key de S3 ("portadas/<guid>.jpg"), no una URL: alcanza con menos espacio
            // que AvatarUrl.
            modelBuilder.Entity<Viaje>(viaje =>
            {
                viaje.Property(v => v.PortadaKey).HasMaxLength(300);
                viaje.Property(v => v.Estado).HasMaxLength(20);
            });

            // Key de S3 del comprobante ("comprobantes/<guid>.pdf"), en un bucket privado.
            modelBuilder.Entity<Gasto>(gasto =>
            {
                gasto.Property(g => g.ComprobanteKey).HasMaxLength(300);
            });

            // Key de S3 del comprobante del pago ("pagos/<guid>.pdf"), en un bucket privado.
            modelBuilder.Entity<Pago>(pago =>
            {
                pago.Property(p => p.ComprobanteKey).HasMaxLength(300);
            });

            // Control de concurrencia optimista sobre los montos que se acumulan. EF agrega
            // "AND <columna> = <valor leído>" al WHERE de cada UPDATE/DELETE: si otro request la
            // cambió entre la lectura y la escritura, no se actualiza ninguna fila y EF lanza
            // DbUpdateConcurrencyException (409 en el middleware) en vez de pisar el valor.
            // Sin esto, dos pagos simultáneos sobre la misma deuda pasaban los dos la validación
            // de saldo pendiente y uno de los dos incrementos se perdía.
            modelBuilder.Entity<DetalleGasto>()
                .Property(d => d.MontoPagado)
                .IsConcurrencyToken();

            modelBuilder.Entity<ParticipanteViaje>()
                .Property(p => p.SaldoTotal)
                .IsConcurrencyToken();

            // Un usuario no puede estar dos veces en el mismo viaje. El chequeo del service no
            // alcanza si llegan dos requests juntos (doble clic en "Aceptar invitación"): los dos
            // leen "no está" antes de que alguno guarde. La base lo garantiza en el INSERT.
            modelBuilder.Entity<ParticipanteViaje>()
                .HasIndex(p => new { p.UsuarioId, p.ViajeId })
                .IsUnique();

            // 1. Configuración de Relación: Un Gasto pertenece a un ParticipanteViaje (El que pagó)
            modelBuilder.Entity<Gasto>()
                .HasOne(g => g.Participante)
                .WithMany(p => p.GastosPagados)
                .HasForeignKey(g => g.ParticipanteId)
                .OnDelete(DeleteBehavior.Restrict); // Evita borrados en cascada infinitos

            // 2. Configuración de Relación: Un DetalleGasto pertenece al ParticipanteViaje que debe la plata
            modelBuilder.Entity<DetalleGasto>()
                .HasOne(dg => dg.Participante)
                .WithMany(p => p.DetallesGastoDebido)
                .HasForeignKey(dg => dg.ParticipanteId)
                .OnDelete(DeleteBehavior.Restrict); // Evita conflictos en base de datos

            // 3. Configuración de Relación opcional por prolijidad: Un DetalleGasto pertenece a un Gasto Maestro
            modelBuilder.Entity<DetalleGasto>()
                .HasOne(dg => dg.Gasto)
                .WithMany(g => g.DetallesGasto)
                .HasForeignKey(dg => dg.GastoId)
                .OnDelete(DeleteBehavior.Cascade); // Si borrás el Gasto, se borran automáticamente sus divisiones

            // Un Pago tiene un Remitente (El participante que transfiere el dinero)
            modelBuilder.Entity<Pago>()
                .HasOne(p => p.Remitente)
                .WithMany(pv => pv.PagosRealizados)
                .HasForeignKey(p => p.RemitenteId)
                .OnDelete(DeleteBehavior.Restrict);

            // Un Pago tiene un Destinatario (El participante que recibe la transferencia)
            modelBuilder.Entity<Pago>()
                .HasOne(p => p.Destinatario)
                .WithMany(pv => pv.PagosRecibidos)
                .HasForeignKey(p => p.DestinatarioId)
                .OnDelete(DeleteBehavior.Restrict);

            // Un Pago pertenece a un Viaje en específico
            modelBuilder.Entity<Pago>()
                .HasOne(p => p.Viaje)
                .WithMany(v => v.Pagos)
                .HasForeignKey(p => p.ViajeId)
                .OnDelete(DeleteBehavior.Cascade);

            // Un Pago se reparte en varios DetalleGasto; cada fila guarda cuánto se aplicó a cada uno
            modelBuilder.Entity<PagoDetalle>(pd =>
            {
                pd.ToTable("PagosDetalle");
                pd.HasOne(x => x.Pago)
                    .WithMany(p => p.DetallesPagados)
                    .HasForeignKey(x => x.PagoId)
                    .OnDelete(DeleteBehavior.Cascade);
                pd.HasOne(x => x.DetalleGasto)
                    .WithMany()
                    .HasForeignKey(x => x.DetalleGastoId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            // Liquidación ("Quedar a mano"): mismas reglas que Pago para el viaje y las partes.
            // Los tramos apuntan a ella con SetNull: si la base borra la liquidación en cascada
            // (al borrar el viaje), no choca con los pagos que todavía la referencian.
            modelBuilder.Entity<Liquidacion>(liquidacion =>
            {
                liquidacion.HasOne(l => l.Viaje)
                    .WithMany()
                    .HasForeignKey(l => l.ViajeId)
                    .OnDelete(DeleteBehavior.Cascade);
                liquidacion.HasOne(l => l.Remitente)
                    .WithMany()
                    .HasForeignKey(l => l.RemitenteId)
                    .OnDelete(DeleteBehavior.Restrict);
                liquidacion.HasOne(l => l.Destinatario)
                    .WithMany()
                    .HasForeignKey(l => l.DestinatarioId)
                    .OnDelete(DeleteBehavior.Restrict);
                liquidacion.HasMany(l => l.Tramos)
                    .WithOne(p => p.Liquidacion)
                    .HasForeignKey(p => p.LiquidacionId)
                    .OnDelete(DeleteBehavior.SetNull);
            });

            // Si se borra el viaje o la cuenta del Admin, la notificación queda (sin el enlace).
            modelBuilder.Entity<Notificacion>(notificacion =>
            {
                notificacion.HasOne(n => n.Viaje)
                    .WithMany()
                    .HasForeignKey(n => n.ViajeId)
                    .OnDelete(DeleteBehavior.SetNull);
                notificacion.HasOne(n => n.EnviadaPor)
                    .WithMany()
                    .HasForeignKey(n => n.EnviadaPorId)
                    .OnDelete(DeleteBehavior.SetNull);
                notificacion.HasIndex(n => new { n.UsuarioId, n.Fecha });
            });

            ConfigurarFechasUtc(modelBuilder);
        }

        // MySQL guarda DATETIME sin zona, así que al leer EF devuelve Kind=Unspecified y el JSON
        // sale sin "Z": el front lo toma como hora local y en producción (servidor en UTC) se ve
        // 3 horas corrido. Estas columnas son momentos exactos que la API genera con UtcNow; al
        // leerlas se marcan como UTC para que salgan como "2026-11-30T18:20:00Z".
        // FechaInicio/FechaFin del viaje, la fecha del gasto y el vencimiento de la invitación
        // quedan afuera a propósito: son días que elige el usuario, no momentos.
        private static void ConfigurarFechasUtc(ModelBuilder modelBuilder)
        {
            var aUtc = new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime, DateTime>(
                v => v.Kind == DateTimeKind.Local ? v.ToUniversalTime() : v,
                v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

            var aUtcNullable = new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime?, DateTime?>(
                v => v.HasValue && v.Value.Kind == DateTimeKind.Local ? v.Value.ToUniversalTime() : v,
                v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);

            modelBuilder.Entity<Notificacion>().Property(n => n.Fecha).HasConversion(aUtc);
            modelBuilder.Entity<Pago>().Property(p => p.Fecha).HasConversion(aUtc);
            modelBuilder.Entity<Liquidacion>().Property(l => l.Fecha).HasConversion(aUtc);
            modelBuilder.Entity<ParticipanteViaje>().Property(p => p.FechaIngreso).HasConversion(aUtc);
            modelBuilder.Entity<Usuario>().Property(u => u.FechaRegistro).HasConversion(aUtc);
            modelBuilder.Entity<Viaje>().Property(v => v.FechaCreacion).HasConversion(aUtc);
            modelBuilder.Entity<Invitacion>().Property(i => i.FechaCreacion).HasConversion(aUtc);
            modelBuilder.Entity<Invitacion>().Property(i => i.FechaRespuesta).HasConversion(aUtcNullable);
        }
    }

}