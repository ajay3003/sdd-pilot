namespace BirkNext.Ui;

/// <summary>What a confirmation asks. Texts are the caller's (English or Norwegian, after the page's language).</summary>
public sealed record ConfirmOptions(string Title, string? Message = null, string ConfirmText = "OK", string CancelText = "Cancel", bool Danger = false);

/// <summary>Asks the user a yes/no question in the kit's dialog (replaces the browser's confirm()). Needs a ConfirmHost in the layout.</summary>
public interface IConfirmService
{
    Task<bool> AskAsync(ConfirmOptions options);
}

/// <summary>One question at a time; a second question waits for the first answer. Without a host on the page the answer is false (never a silent yes).</summary>
public sealed class ConfirmService : IConfirmService
{
    public sealed record Question(ConfirmOptions Options, TaskCompletionSource<bool> Answer);

    private readonly SemaphoreSlim _one = new(1, 1);
    public Question? Current { get; private set; }
    public event Action? Changed;
    /// <summary>True while a ConfirmHost is on the page to show the question.</summary>
    public bool HasHost => Changed is not null;

    public async Task<bool> AskAsync(ConfirmOptions options)
    {
        await _one.WaitAsync();
        try
        {
            if (Changed is null) return false;
            var question = new Question(options, new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously));
            Current = question;
            Changed?.Invoke();
            return await question.Answer.Task;
        }
        finally
        {
            Current = null;
            Changed?.Invoke();
            _one.Release();
        }
    }

    public void Answer(bool yes) => Current?.Answer.TrySetResult(yes);
}

public static class ConfirmExtensions
{
    /// <summary>
    /// Asks in the kit's dialog when a ConfirmHost is on the page; otherwise (a component rendered on its own, outside the app's layout)
    /// falls back to the browser's confirm() so the question is still asked — never a silent yes. A browser that refuses JS answers no.
    /// </summary>
    public static async Task<bool> ConfirmAsync(this IServiceProvider services, Microsoft.JSInterop.IJSRuntime js, ConfirmOptions options)
    {
        if (services.GetService(typeof(IConfirmService)) is ConfirmService { HasHost: true } kit) return await kit.AskAsync(options);
        if (services.GetService(typeof(IConfirmService)) is IConfirmService other and not ConfirmService) return await other.AskAsync(options);
        try { return await js.InvokeAsync<bool>("confirm", new object?[] { options.Message is { Length: > 0 } m ? $"{options.Title} {m}" : options.Title }); }
        catch (Microsoft.JSInterop.JSException) { return false; }
    }
}

public static class UiServiceCollectionExtensions
{
    /// <summary>Registers the kit's services (the confirm dialog).</summary>
    public static Microsoft.Extensions.DependencyInjection.IServiceCollection AddBirkNextUi(this Microsoft.Extensions.DependencyInjection.IServiceCollection services)
    {
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddScoped<IConfirmService, ConfirmService>(services);
        return services;
    }
}
