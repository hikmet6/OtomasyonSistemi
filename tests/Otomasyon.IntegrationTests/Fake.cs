using System.Reflection;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// A fake of a wide client interface: every call goes to one handler with the method's name and arguments, which answers
/// with the task the method returns. A call the handler does not expect fails the test there.
/// </summary>
public class Fake : DispatchProxy
{
    private Func<string, object?[], Task<object>> handler = null!;

    public static T Of<T>(Func<string, object?[], Task<object>> handler) where T : class
    {
        var proxy = Create<T, Fake>();
        ((Fake)(object)proxy).handler = handler;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var answer = handler(targetMethod!.Name, args ?? []);
        var resultType = targetMethod.ReturnType.GetGenericArguments().Single();
        return typeof(Fake).GetMethod(nameof(Cast), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(resultType).Invoke(null, [answer]);
    }

    private static async Task<T> Cast<T>(Task<object> answer) => (T)await answer;
}
