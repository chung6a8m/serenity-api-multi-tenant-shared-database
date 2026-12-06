using System.Text.Json;
using System.Text.Json.Serialization;

namespace SerenityApi.Sdk;

/// <summary>
/// Represents a field that can be absent. Use JsonIgnoreCondition.WhenWritingDefault on the property
/// to omit an unset field. Use a nullable T when an explicitly assigned null is accepted.
/// </summary>
[JsonConverter(typeof(OptionalConverterFactory))]
public readonly struct Optional<T>(T value)
{
    public bool IsSet { get; } = true;
    public T Value => IsSet ? value : throw new InvalidOperationException("The field was omitted");

    public static implicit operator Optional<T>(T value) => new(value);
}

internal sealed class OptionalConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) =>
        typeToConvert.IsGenericType && typeToConvert.GetGenericTypeDefinition() == typeof(Optional<>);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(OptionalConverter<>)
            .MakeGenericType(typeToConvert.GetGenericArguments()[0]))!;

    private sealed class OptionalConverter<T> : JsonConverter<Optional<T>>
    {
        public override Optional<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            new(JsonSerializer.Deserialize<T>(ref reader, options)!);

        public override void Write(Utf8JsonWriter writer, Optional<T> value, JsonSerializerOptions options)
        {
            if (!value.IsSet)
                throw new JsonException("An unset field must be omitted");
            JsonSerializer.Serialize(writer, value.Value, options);
        }
    }
}
