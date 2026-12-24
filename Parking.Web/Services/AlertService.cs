namespace Parking.Web.Services;

public enum AlertKind { Success, Info, Warning, Danger }
public sealed record AlertMessage(Guid Id, AlertKind Kind, string Text);

public sealed class AlertService
{
    private readonly List<AlertMessage> messages = [];
    public IReadOnlyList<AlertMessage> Messages => messages;
    public event Action? Changed;

    public void Show(AlertKind kind, string text)
    {
        // The latest result replaces the previous one, so alerts never pile up.
        messages.Clear();
        messages.Add(new AlertMessage(Guid.NewGuid(), kind, text));
        Changed?.Invoke();
    }

    public void Dismiss(Guid id)
    {
        messages.RemoveAll(message => message.Id == id);
        Changed?.Invoke();
    }
}
