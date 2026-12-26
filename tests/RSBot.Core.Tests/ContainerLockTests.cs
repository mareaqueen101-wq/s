using System.Reflection;
using Xunit;

namespace RSBot.Core.Tests;

// CODE-01 (hardening, not a reproduced bug): RSBot.Training.Container.Lock was settable and assigned in Register().
// A second assignment would replace the lock while another thread might hold the old one. The lock must be created
// once, where it is declared, and must not be reassignable.
public class ContainerLockTests
{
    [Fact]
    public void Lock_HasNoSetter()
    {
        var property = typeof(RSBot.Training.Container).GetProperty(
            nameof(RSBot.Training.Container.Lock),
            BindingFlags.Public | BindingFlags.Static
        );

        Assert.NotNull(property);
        Assert.Null(property.SetMethod);
    }

    [Fact]
    public void Lock_IsNotNull_BeforeRegister()
    {
        Assert.NotNull(RSBot.Training.Container.Lock);
    }
}
