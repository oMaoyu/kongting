using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

internal static class WinRT
{
    private static readonly MethodInfo AsTask = Type.GetType(
        "System.WindowsRuntimeSystemExtensions, System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089")
        .GetMethods().First(m => m.Name == "AsTask" && m.IsGenericMethod && m.GetGenericArguments().Length == 1
            && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.Name.StartsWith("IAsyncOperation"));

    // .NET Framework 内置 WinRT 投影，沿用现有构建方式，不额外分发 Windows SDK。
    internal static async Task<object> InvokeAsync(MethodInfo method, object instance, params object[] args)
    {
        var operation = method.Invoke(instance, args);
        var task = (Task)AsTask.MakeGenericMethod(method.ReturnType.GetGenericArguments()).Invoke(null, new[] { operation });
        await task;
        return task.GetType().GetProperty("Result").GetValue(task);
    }
}
