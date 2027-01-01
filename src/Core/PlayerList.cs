using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace Radiofrog.Core
{
    /// <summary>
    /// Liste der Player, die sich im laufenden Betrieb erweitern lässt (dritter Player). Jede Änderung ersetzt das Feld durch eine
    /// neue Kopie; wer gerade durchläuft (der Audio-Thread), arbeitet unbeirrt mit seiner alten Momentaufnahme weiter.
    /// </summary>
    public sealed class PlayerList : IReadOnlyList<Player>
    {
        volatile Player[] _a;
        readonly object _gate = new object();
        public PlayerList(params Player[] players) { _a = players.ToArray(); }
        public int Count => _a.Length;
        public Player this[int i] => _a[i];
        public IEnumerator<Player> GetEnumerator() => ((IEnumerable<Player>)_a).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public void Add(Player p) { lock (_gate) _a = _a.Concat(new[] { p }).ToArray(); }
        public bool Remove(Player p) { lock (_gate) { if (!_a.Contains(p)) return false; _a = _a.Where(x => x != p).ToArray(); return true; } }
    }
}
