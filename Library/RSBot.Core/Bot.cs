using System;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.Plugins;

namespace RSBot.Core;

public class Bot
{
    private readonly object _lock = new();
    private Task _workerTask;
    private bool _startPending;

    /// <summary>
    ///     Gets or sets a value indicating whether this <see cref="Bot" /> is running.
    /// </summary>
    /// <value>
    ///     <c>true</c> if running; otherwise, <c>false</c>.
    /// </value>
    public volatile bool Running;

    /// <summary>
    ///     Gets a value indicating whether the running bot loop is temporarily paused.
    /// </summary>
    public volatile bool Paused;

    /// <summary>
    ///     Gets or sets to the <see cref="CancellationToken" />
    /// </summary>
    public CancellationTokenSource TokenSource;

    /// <summary>
    ///     Gets the base.
    /// </summary>
    /// <value>
    ///     The base.
    /// </value>
    public IBotbase Botbase { get; private set; }
    public IBotbaseView BotbaseView { get; private set; }
    public string ActivityState { get; private set; } = string.Empty;

    /// <summary>
    ///     Updates the read-only activity label displayed by status surfaces such as the Summary Overlay.
    /// </summary>
    public void SetActivityState(string state)
    {
        ActivityState = state ?? string.Empty;
    }

    /// <summary>
    ///     Sets the botbase.
    /// </summary>
    /// <param name="botBase">The bot base.</param>
    public void SetBotbase(IBotbase botBase)
    {
        Botbase = botBase;

        EventManager.FireEvent("OnSetBotbase", botBase);
    }

    public void SetBotbaseView(IBotbaseView botBaseView)
    {
        BotbaseView = botBaseView;
        EventManager.FireEvent("OnSetBotbaseView", botBaseView);
    }

    /// <summary>
    ///     Starts this instance.
    /// </summary>
    public void Start()
    {
        CancellationTokenSource tokenSource;

        lock (_lock)
        {
            if (Running || Botbase == null)
                return;

            if (_workerTask != null && !_workerTask.IsCompleted)
            {
                // The previous worker is still finishing after Stop. Start the next worker only after it exits,
                // so that exactly one worker runs (UX-01).
                if (!_startPending)
                {
                    _startPending = true;
                    _workerTask.ContinueWith(_ => StartPendingWorker(), TaskScheduler.Default);
                }

                return;
            }

            tokenSource = new CancellationTokenSource();
            TokenSource = tokenSource;
            Paused = false;
            Running = true;
            _workerTask = Task.Run(() => RunAsync(tokenSource), tokenSource.Token);
        }
    }

    private void StartPendingWorker()
    {
        lock (_lock)
        {
            if (!_startPending)
                return;

            _startPending = false;
        }

        Start();
    }

    /// <summary>
    ///     Temporarily pauses bot ticks without disconnecting the session or stopping the worker loop.
    /// </summary>
    public void Pause()
    {
        lock (_lock)
        {
            if (!Running || Paused)
                return;

            Paused = true;
        }

        EventManager.FireEvent("OnPauseBot");
        Log.Notify($"Paused bot {Botbase?.Name}");
        Log.Status("Bot paused");
    }

    /// <summary>
    ///     Resumes bot ticks after a pause.
    /// </summary>
    public void Resume()
    {
        lock (_lock)
        {
            if (!Running || !Paused)
                return;

            Paused = false;
        }

        EventManager.FireEvent("OnResumeBot");
        Log.Notify($"Resumed bot {Botbase?.Name}");
        Log.Status("Bot running");
    }

    private async Task RunAsync(CancellationTokenSource tokenSource)
    {
        var token = tokenSource.Token;

        try
        {
            EventManager.FireEvent("OnStartBot");
            Botbase.Start();

            while (!token.IsCancellationRequested)
            {
                if (Game.Ready && !Paused)
                    Botbase.Tick();

                await Task.Delay(100, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Log.Fatal(ex);
        }
        finally
        {
            if (ReferenceEquals(TokenSource, tokenSource))
            {
                Paused = false;
                Running = false;
            }
        }
    }

    /// <summary>
    ///     Stops this instance.
    /// </summary>
    public void Stop()
    {
        CancellationTokenSource tokenSource;

        lock (_lock)
        {
            // A Stop after a Start that is waiting for the previous worker cancels that pending start.
            _startPending = false;

            if (!Running)
                return;

            Paused = false;
            Running = false;
            ActivityState = string.Empty;
            tokenSource = TokenSource;
        }

        if (tokenSource != null && !tokenSource.IsCancellationRequested)
            tokenSource.Cancel();

        EventManager.FireEvent("OnStopBot");
        Log.Notify($"Stopping bot {Botbase?.Name}");

        CancelActionOnStop();

        Game.SelectedEntity = null;

        ScriptManager.Stop();
        ShoppingManager.Stop();
        PickupManager.Stop();
        Botbase?.Stop();

        Log.Notify($"Stopped bot {Botbase?.Name}");
        Log.Status("Bot stopped");
    }

    private void CancelActionOnStop()
    {
        var player = Game.Player;
        if (player == null || !player.InAction)
            return;

        _ = CancelActionOnStopAsync();

        async Task CancelActionOnStopAsync()
        {
            const int attempts = 5;
            const int retryDelay = 1000;

            for (var i = 0; i < attempts; i++)
            {
                if (Running || !Game.Ready || !ReferenceEquals(Game.Player, player) || !player.InAction)
                    return;

                SkillManager.CancelAction(0);

                if (i == attempts - 1)
                    return;

                await Task.Delay(retryDelay).ConfigureAwait(false);
            }
        }
    }
}
