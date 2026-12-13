using System.Reflection;
using Hangfire;
using Hangfire.Storage;
using Hangfire.Storage.Monitoring;

namespace ValuePulse.Backend.IntegrationTests.Infrastructure;

/// <summary>
/// Storage for the Testing host: it holds no data and opens no network connection.
/// Hangfire's PostgreSQL storage connects while the host is built, so tests swap it
/// for this one. Reads return empty values and writes are ignored.
/// </summary>
public sealed class TestHangfireStorage : JobStorage
{
    public override IMonitoringApi GetMonitoringApi() => EmptyProxy<IMonitoringApi>.Create();

    public override IStorageConnection GetConnection() => EmptyProxy<IStorageConnection>.Create();

    private class EmptyProxy<T> : DispatchProxy where T : class
    {
        public static T Create() => DispatchProxy.Create<T, EmptyProxy<T>>();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var type = targetMethod?.ReturnType;
            if (type is null || type == typeof(void)) return null;
            if (type == typeof(Task)) return Task.CompletedTask;
            if (type.IsValueType) return Activator.CreateInstance(type);
            if (type == typeof(string)) return string.Empty;
            if (type.IsArray) return Array.CreateInstance(type.GetElementType()!, 0);
            if (type.IsGenericType)
            {
                var def = type.GetGenericTypeDefinition();
                var args = type.GetGenericArguments();
                if (def == typeof(Task<>))
                    return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(args[0])
                        .Invoke(null, new[] { args[0].IsValueType ? Activator.CreateInstance(args[0]) : null });
                if (args.Length == 1 && type.IsAssignableFrom(typeof(List<>).MakeGenericType(args[0])))
                    return Activator.CreateInstance(typeof(List<>).MakeGenericType(args[0]));
                if (args.Length == 2 && type.IsAssignableFrom(typeof(Dictionary<,>).MakeGenericType(args)))
                    return Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(args));
            }
            if (type.IsInterface)
                return typeof(EmptyProxy<>).MakeGenericType(type).GetMethod(nameof(Create))!.Invoke(null, null);
            return null;
        }
    }
}
