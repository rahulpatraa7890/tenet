using System.Reflection;
using Tenet.Core.Redaction;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

/// <summary>
/// R-SEC-1 and SPEC.md §6: stores accept only records whose text fields are <see cref="Redacted{T}"/>, so a write that
/// skips the redactor does not compile. Guards the capture stores against a plain <c>string</c> slipping in later.
/// </summary>
public sealed class StoreInputRedactionTests
{
    private static readonly Type[] InputRecords = [typeof(NewSession), typeof(NewEvent), typeof(NewAiEdit), typeof(NewCommit)];

    [Fact]
    public void FR15_StoreInputRecords_HaveNoPlainTextProperty()
    {
        PropertyInfo[] properties =
        [
            .. typeof(NewSession).GetProperties(),
            .. typeof(NewEvent).GetProperties(),
            .. typeof(NewAiEdit).GetProperties(),
            .. typeof(NewCommit).GetProperties(),
        ];

        Assert.Equal(23, properties.Length);
        Assert.Empty(properties
            .Where(property => CarriesPlainText(property.PropertyType))
            .Select(property => $"{property.DeclaringType!.Name}.{property.Name}"));
    }

    [Fact]
    public void FR15_StoreWriteMethods_TakeOnlyAnInputRecordAndAToken()
    {
        MethodInfo[] methods =
        [
            .. typeof(ISessionStore).GetMethods(),
            .. typeof(IEventStore).GetMethods(),
            .. typeof(IAiEditStore).GetMethods(),
            .. typeof(ICommitStore).GetMethods(),
        ];
        var writes = methods.Where(method => method.Name.StartsWith("Add", StringComparison.Ordinal)).ToList();

        Assert.Equal(4, writes.Count);
        Assert.All(writes, method =>
        {
            var parameters = method.GetParameters().Select(p => p.ParameterType).ToArray();
            Assert.Equal(2, parameters.Length);
            Assert.Contains(parameters[0], InputRecords);
            Assert.Equal(typeof(CancellationToken), parameters[1]);
        });
    }

    [Theory]
    [InlineData(typeof(string), true)]
    [InlineData(typeof(string[]), true)]
    [InlineData(typeof(IReadOnlyList<string>), true)]
    [InlineData(typeof(Redacted<string>), false)]
    [InlineData(typeof(IReadOnlyList<Redacted<string>>), false)]
    [InlineData(typeof(DateTimeOffset), false)]
    public void CarriesPlainText_SeesStringsInsideArraysAndGenerics(Type type, bool expected)
    {
        Assert.Equal(expected, CarriesPlainText(type));
    }

    private static bool CarriesPlainText(Type type) =>
        type == typeof(string)
        || (type.IsArray && CarriesPlainText(type.GetElementType()!))
        || (type.IsGenericType
            && type.GetGenericTypeDefinition() != typeof(Redacted<>)
            && type.GetGenericArguments().Any(CarriesPlainText));
}
