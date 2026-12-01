namespace SiteWidget;

public enum AlertKind { None, Down, Recovered, Reminder }

/// <summary>
/// Решает, когда поднимать тревогу: после N провалов подряд, потом (по желанию) напоминания,
/// и одно сообщение о восстановлении. Единичный сбой не будит.
/// </summary>
public sealed class AlertTracker
{
    private sealed class State
    {
        public int Fails;
        public bool Alerted;
        public DateTime SinceUtc;
        public DateTime LastAlertUtc;
    }

    private readonly Dictionary<string, State> _states = new();

    /// <summary>Сколько целей сейчас в состоянии «тревога».</summary>
    public int ActiveCount => _states.Values.Count(s => s.Alerted);

    public AlertKind Update(string key, bool isDown, int threshold, int repeatMinutes, out TimeSpan downFor)
    {
        downFor = TimeSpan.Zero;
        if (!_states.TryGetValue(key, out var s)) _states[key] = s = new State();
        var now = DateTime.UtcNow;

        if (isDown)
        {
            if (s.Fails == 0) s.SinceUtc = now;
            s.Fails++;
            downFor = now - s.SinceUtc;

            if (!s.Alerted && s.Fails >= threshold)
            {
                s.Alerted = true;
                s.LastAlertUtc = now;
                return AlertKind.Down;
            }
            if (s.Alerted && repeatMinutes > 0 && now - s.LastAlertUtc >= TimeSpan.FromMinutes(repeatMinutes))
            {
                s.LastAlertUtc = now;
                return AlertKind.Reminder;
            }
            return AlertKind.None;
        }

        var wasAlerted = s.Alerted;
        if (s.Fails > 0) downFor = now - s.SinceUtc;
        s.Fails = 0;
        s.Alerted = false;
        return wasAlerted ? AlertKind.Recovered : AlertKind.None;
    }

    /// <summary>Забываем цели, которых больше нет в конфиге (или у которых выключен алерт).</summary>
    public void Prune(IEnumerable<string> liveKeys)
    {
        var live = liveKeys.ToHashSet();
        foreach (var k in _states.Keys.Where(k => !live.Contains(k)).ToList())
            _states.Remove(k);
    }

    public static string FormatSpan(TimeSpan t) =>
        t.TotalSeconds < 90 ? $"{(int)t.TotalSeconds} с"
        : t.TotalMinutes < 90 ? $"{(int)t.TotalMinutes} мин"
        : $"{(int)t.TotalHours} ч {t.Minutes} мин";
}
