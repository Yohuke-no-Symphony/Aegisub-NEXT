using Spectre.Console.Cli;

namespace AegiNext.Cli;

/// <summary>A lightweight command registrar; commands are defined through mappings between instances and specific types.</summary>
public sealed class CliTypeRegistrar : ITypeRegistrar
{
    private readonly Dictionary<Type, List<Type>> implementations = [];
    private readonly Dictionary<Type, List<Func<object>>> factories = [];

    /// <summary>The implementation type corresponding to the registration service.</summary>
    public void Register(Type service, Type implementation)
    {
        if (!implementations.TryGetValue(service, out var types))
        {
            types = [];
            implementations.Add(service, types);
        }
        types.Add(implementation);
    }

    /// <summary>Register the service instances owned by the host.</summary>
    public void RegisterInstance(Type service, object implementation)
    {
        RegisterLazy(service, () => implementation);
    }

    /// <summary>Services created after the registration process has been delayed.</summary>
    public void RegisterLazy(Type service, Func<object> factory)
    {
        if (!factories.TryGetValue(service, out var values))
        {
            values = [];
            factories.Add(service, values);
        }
        values.Add(factory);
    }

    /// <summary>Created a parser for this command execution.</summary>
    public ITypeResolver Build()
    {
        return new CliTypeResolver(implementations, factories);
    }
}
