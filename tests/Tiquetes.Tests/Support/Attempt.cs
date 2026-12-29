namespace Tiquetes.Tests.Support;

public static class Attempt
{
    /// <summary>Ejecuta y devuelve el error, o <c>null</c> si salió bien: para comparar intentos simultáneos.</summary>
    public static async Task<Exception?> RunAsync(Func<Task> action)
    {
        try
        {
            await action();
            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }
}
