using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core.Event;

namespace RSBot.Core.Components;

/// <summary>Fixed, credential-free operations exposed by local session controllers.</summary>
public enum LocalSessionCommand
{
    GetStatus,
    StartClient,
    StartClientless,
    SwitchToClientless,
    Disconnect,
    SetClientVisible,
    StartLogin,
    SelectCharacter,
}

/// <summary>Safe session state; deliberately contains no account identifiers or credentials.</summary>
public sealed class LocalSessionSnapshot
{
    public bool GeneralAvailable { get; init; } = true;
    public bool ClientRunning { get; init; }
    public int ClientProcessId { get; init; }
    public bool Clientless { get; init; }
    public bool GatewayConnected { get; init; }
    public bool AgentConnected { get; init; }
    public bool LoginPending { get; init; }
    public IReadOnlyList<string> Characters { get; init; } = Array.Empty<string>();
}

public sealed class LocalSessionCommandResult
{
    public bool Success { get; }
    public string Error { get; }
    public string Message { get; }
    public LocalSessionSnapshot Status { get; }

    private LocalSessionCommandResult(bool success, string error, string message, LocalSessionSnapshot status)
    {
        Success = success;
        Error = error;
        Message = message;
        Status = status;
    }

    public static LocalSessionCommandResult Completed(string message = null, LocalSessionSnapshot status = null) =>
        new(true, null, message, status);

    public static LocalSessionCommandResult Rejected(string error) =>
        new(false, error ?? "Session command was rejected.", null, null);
}

/// <summary>A typed request shared by the bridge and General plugin without either assembly referencing the other.</summary>
public sealed class LocalSessionControlRequest
{
    private readonly TaskCompletionSource<LocalSessionCommandResult> _completion = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    public LocalSessionCommand Command { get; }
    public string CharacterName { get; }
    public bool ClientVisible { get; }
    public Task<LocalSessionCommandResult> Completion => _completion.Task;

    public LocalSessionControlRequest(
        LocalSessionCommand command,
        string characterName = null,
        bool clientVisible = false
    )
    {
        Command = command;
        CharacterName = characterName;
        ClientVisible = clientVisible;
    }

    public bool Complete(LocalSessionCommandResult result) => _completion.TrySetResult(result);
}

public static class LocalSessionControl
{
    public const string RequestEventName = "OnLocalSessionControlRequested";
    private static readonly TimeSpan HandlerTimeout = TimeSpan.FromSeconds(3);

    public static async Task<LocalSessionCommandResult> ExecuteAsync(
        LocalSessionControlRequest request,
        CancellationToken token = default
    )
    {
        if (request == null)
            throw new ArgumentNullException(nameof(request));

        EventManager.FireEvent(RequestEventName, request);
        try
        {
            return await request.Completion.WaitAsync(HandlerTimeout, token).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return LocalSessionCommandResult.Rejected("General session controller is unavailable or did not respond.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return LocalSessionCommandResult.Rejected("Session command was cancelled.");
        }
    }
}
