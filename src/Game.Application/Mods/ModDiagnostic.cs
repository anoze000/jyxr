namespace Game.Application.Mods;

// Preserve exception types and full diagnostics for logs and callers. The UI can re-render
// the same issue in a different language without trying to parse an exception message.
public sealed record ModDiagnostic(string Code, params string[] Arguments)
{
    public static ModDiagnostic? From(Exception error) => error.Data[typeof(ModDiagnostic)] as ModDiagnostic;

    internal static T Attach<T>(T error, string code, params string[] arguments) where T : Exception
    {
        error.Data[typeof(ModDiagnostic)] = new ModDiagnostic(code, arguments);
        return error;
    }
}
