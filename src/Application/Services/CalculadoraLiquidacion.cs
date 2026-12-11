using System;
using System.Collections.Generic;
using System.Linq;

namespace Application.Services
{
    // Cálculos de "Quedar a mano" (liquidación optimizada), sin acceso a datos para poder
    // probarlos aislados.
    //
    // Las deudas pendientes forman un grafo dirigido: deudor → acreedor, con capacidad igual a
    // lo que falta pagar. Una transferencia de A a B se puede registrar si existen caminos de
    // deuda de A a B que alcancen el monto: cada tramo del camino es un pago común que cancela
    // una deuda real, y los intermedios reciben y entregan lo mismo, así que su saldo no cambia.
    public static class CalculadoraLiquidacion
    {
        private const decimal Tolerancia = 0.005m;

        public sealed record Transferencia(int RemitenteId, int DestinatarioId, decimal Monto);

        // Suma lo pendiente por par (deudor, acreedor). Ignora lo que ya está saldado.
        public static Dictionary<(int Deudor, int Acreedor), decimal> ArmarCapacidades(
            IEnumerable<(int DeudorId, int AcreedorId, decimal Pendiente)> deudas)
        {
            var capacidades = new Dictionary<(int, int), decimal>();
            foreach (var (deudor, acreedor, pendiente) in deudas)
            {
                if (deudor == acreedor || pendiente <= 0) continue;
                capacidades[(deudor, acreedor)] = capacidades.GetValueOrDefault((deudor, acreedor)) + pendiente;
            }
            return capacidades;
        }

        // Saldo neto de cada persona según lo pendiente: positivo = tiene para cobrar,
        // negativo = debe. Es el mismo criterio que ParticipanteViaje.SaldoTotal.
        public static Dictionary<int, decimal> SaldosNetos(
            IReadOnlyDictionary<(int Deudor, int Acreedor), decimal> capacidades)
        {
            var saldos = new Dictionary<int, decimal>();
            foreach (var ((deudor, acreedor), monto) in capacidades)
            {
                saldos[deudor] = saldos.GetValueOrDefault(deudor) - monto;
                saldos[acreedor] = saldos.GetValueOrDefault(acreedor) + monto;
            }
            return saldos;
        }

        // Flujo máximo de origen a destino, sin pasar del tope (Edmonds-Karp: caminos de
        // aumento más cortos primero). Devuelve el monto alcanzado y los tramos que lo
        // componen, ya netos: si un par terminara con flujo en los dos sentidos, se compensa.
        public static (decimal Monto, List<Transferencia> Tramos) FlujoMaximo(
            IReadOnlyDictionary<(int Deudor, int Acreedor), decimal> capacidades,
            int origen, int destino, decimal tope)
        {
            var flujo = new Dictionary<(int, int), decimal>();
            var vecinos = new Dictionary<int, HashSet<int>>();
            foreach (var (u, v) in capacidades.Keys)
            {
                // El residual se recorre en los dos sentidos: hacia adelante por la deuda y
                // hacia atrás para deshacer flujo ya asignado.
                (vecinos.TryGetValue(u, out var a) ? a : vecinos[u] = []).Add(v);
                (vecinos.TryGetValue(v, out var b) ? b : vecinos[v] = []).Add(u);
            }

            decimal Residual(int u, int v) =>
                capacidades.GetValueOrDefault((u, v)) - flujo.GetValueOrDefault((u, v)) + flujo.GetValueOrDefault((v, u));

            decimal total = 0;
            while (total < tope && origen != destino)
            {
                // BFS por el grafo residual.
                var previo = new Dictionary<int, int> { [origen] = origen };
                var cola = new Queue<int>();
                cola.Enqueue(origen);
                while (cola.Count > 0 && !previo.ContainsKey(destino))
                {
                    var u = cola.Dequeue();
                    if (!vecinos.TryGetValue(u, out var siguientes)) continue;
                    foreach (var v in siguientes.OrderBy(x => x))
                    {
                        if (previo.ContainsKey(v) || Residual(u, v) <= 0) continue;
                        previo[v] = u;
                        cola.Enqueue(v);
                    }
                }

                if (!previo.ContainsKey(destino)) break;

                var aumento = tope - total;
                for (var v = destino; v != origen; v = previo[v])
                    aumento = Math.Min(aumento, Residual(previo[v], v));

                for (var v = destino; v != origen; v = previo[v])
                {
                    var u = previo[v];
                    // Primero se deshace flujo en sentido contrario, después se suma.
                    var deshacer = Math.Min(aumento, flujo.GetValueOrDefault((v, u)));
                    if (deshacer > 0) flujo[(v, u)] -= deshacer;
                    if (aumento - deshacer > 0)
                        flujo[(u, v)] = flujo.GetValueOrDefault((u, v)) + (aumento - deshacer);
                }

                total += aumento;
            }

            var tramos = new List<Transferencia>();
            foreach (var ((u, v), f) in flujo)
            {
                var neto = f - flujo.GetValueOrDefault((v, u));
                if (neto > 0) tramos.Add(new Transferencia(u, v, neto));
            }

            return (total, tramos.OrderBy(t => t.RemitenteId == origen ? 0 : 1)
                .ThenBy(t => t.RemitenteId).ThenBy(t => t.DestinatarioId).ToList());
        }

        // Plan con pocas transferencias (heurística voraz; el mínimo exacto es NP-difícil). La
        // idea es la del front, con dos diferencias:
        // - Solo se emparejan personas unidas por caminos de deuda, así todo lo que sugiere el
        //   plan se puede registrar después con RegistrarLiquidacion.
        // - En cada paso se prefiere la transferencia que deja a alguien en cero (es lo que
        //   achica el plan); entre esas, la de mayor monto. Si ninguna lo logra porque los
        //   caminos limitan el monto, se toma la de mayor monto.
        // Cada transferencia se aplica sobre una copia del grafo antes de buscar la siguiente.
        public static List<Transferencia> CalcularPlan(
            IReadOnlyDictionary<int, decimal> saldos,
            IReadOnlyDictionary<(int Deudor, int Acreedor), decimal> capacidades)
        {
            var saldo = saldos.ToDictionary(s => s.Key, s => s.Value);
            var capacidad = capacidades.ToDictionary(c => c.Key, c => c.Value);
            var plan = new List<Transferencia>();

            while (true)
            {
                Transferencia? siguiente = null;
                var saldaAAlguien = false;

                var deudores = saldo.Where(s => s.Value < -Tolerancia)
                    .OrderBy(s => s.Value).ThenBy(s => s.Key).Select(s => s.Key).ToList();
                var acreedores = saldo.Where(s => s.Value > Tolerancia)
                    .OrderByDescending(s => s.Value).ThenBy(s => s.Key).Select(s => s.Key).ToList();

                foreach (var deudor in deudores)
                {
                    foreach (var acreedor in acreedores)
                    {
                        // Montos con dos decimales como máximo, truncados: así el front puede
                        // mandar el mismo número al registrar. Los restos de redondeo (repartos en
                        // tercios, por ejemplo) quedan sin sugerir.
                        var tope = Math.Round(Math.Min(-saldo[deudor], saldo[acreedor]), 2, MidpointRounding.ToZero);
                        if (tope < 0.01m) continue;
                        var (posible, _) = FlujoMaximo(capacidad, deudor, acreedor, tope);
                        var monto = Math.Round(posible, 2, MidpointRounding.ToZero);
                        if (monto < 0.01m) continue;

                        var salda = monto == tope;
                        var mejor = siguiente == null
                            || (salda && !saldaAAlguien)
                            || (salda == saldaAAlguien && monto > siguiente.Monto);
                        if (!mejor) continue;

                        siguiente = new Transferencia(deudor, acreedor, monto);
                        saldaAAlguien = salda;
                    }
                }

                if (siguiente == null) return plan;
                var (_, tramos) = FlujoMaximo(capacidad, siguiente.RemitenteId, siguiente.DestinatarioId, siguiente.Monto);

                foreach (var tramo in tramos)
                    capacidad[(tramo.RemitenteId, tramo.DestinatarioId)] -= tramo.Monto;
                saldo[siguiente.RemitenteId] += siguiente.Monto;
                saldo[siguiente.DestinatarioId] -= siguiente.Monto;
                plan.Add(siguiente);
            }
        }
    }
}
