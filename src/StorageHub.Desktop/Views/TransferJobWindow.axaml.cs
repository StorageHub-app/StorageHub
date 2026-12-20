using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace StorageHub.Desktop.Views;

/// <summary>
/// One transfer job's details, over the queue it was opened from.
/// </summary>
/// <remarks>
/// Read again once a second while it is open, as the agent's own window is; the timer stops and
/// the model's agent connection closes with the window.
/// </remarks>
public partial class TransferJobWindow : Window
{
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(1) };

    public TransferJobWindow()
    {
        AvaloniaXamlLoader.Load(this);
        _refresh.Tick += async (_, _) =>
        {
            if (DataContext is TransferJobModel model) await model.RefreshAsync().ConfigureAwait(true);
        };

        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            Close();
            e.Handled = true;
        }, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);

        Opened += async (_, _) =>
        {
            if (DataContext is TransferJobModel model)
            {
                model.CloseRequested += (_, _) => Close();
                await model.RefreshAsync().ConfigureAwait(true);
            }

            _refresh.Start();
        };

        Closed += async (_, _) =>
        {
            _refresh.Stop();
            if (DataContext is TransferJobModel model) await model.DisposeAsync().ConfigureAwait(true);
        };
    }

    /// <summary>The details of a job row of the queue.</summary>
    internal static TransferJobWindow For(TransferQueueModel queue, TransferRow row) =>
        new() { DataContext = new TransferJobModel(queue, row) };
}
