using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Clubhouse.App;

/// <summary>Runs work on the UI thread. The desktop app posts to Avalonia's dispatcher; tests run it at once.</summary>
public interface IUiDispatcher
{
    void Post(Action action);
}

/// <summary>Runs actions immediately on the calling thread (tests and headless use).</summary>
public sealed class ImmediateDispatcher : IUiDispatcher
{
    public void Post(Action action) => action();
}

/// <summary>
/// The world's single writer. Every command runs here, one at a time, off the UI thread, so a long Continue never
/// freezes the window. Screens read the world only while nothing is running (the shell disables them meanwhile).
/// </summary>
public sealed class GameWorker : IDisposable
{
    readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<T> Run<T>(Func<T> work)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try { return await Task.Run(work).ConfigureAwait(false); }
        finally { _gate.Release(); }
    }

    public Task Run(Action work) => Run(() => { work(); return true; });

    public void Dispose() => _gate.Dispose();
}

public abstract class ViewModelBase : ObservableObject;

/// <summary>Display formats shared by the screens.</summary>
public static class Format
{
    // The build uses invariant globalization: the invariant culture gives English day and month names.
    static readonly CultureInfo Uk = CultureInfo.InvariantCulture;

    /// <summary>£950, £12.5k, £3.40m, -£1.20m.</summary>
    public static string Money(long amount)
    {
        string sign = amount < 0 ? "-" : "";
        double a = Math.Abs((double)amount);
        string body = a >= 1_000_000 ? (a / 1_000_000).ToString("0.00", Uk) + "m"
                    : a >= 10_000 ? (a / 1_000).ToString("0.#", Uk) + "k"
                    : a.ToString("N0", Uk);
        return $"{sign}£{body}";
    }

    /// <summary>The position chip's style class: GK to <c>gk</c> and so on.</summary>
    public static string PositionClass(string position) => position switch { "GK" => "gk", "DF" => "df", "MF" => "mf", "FW" => "fw", _ => "" };

    /// <summary>A 0xRRGGBB colour as <c>#RRGGBB</c>, which the views turn into a brush.</summary>
    public static string Hex(uint rgb) => "#" + (rgb & 0xFFFFFF).ToString("X6", Uk);

    public static string Date(DateOnly d) => d.ToString("ddd d MMM yyyy", Uk);
    public static string ShortDate(DateOnly d) => d.ToString("d MMM yyyy", Uk);
}
