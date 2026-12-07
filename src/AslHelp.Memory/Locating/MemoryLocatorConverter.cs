using AslHelp.Memory.Scanning;
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AslHelp.Memory.Locating;

/// <summary>
///     Reads a <see cref="MemoryLocator"/> from JSON: an object whose keys are the route names and whose values are
///     arrays of steps.
/// </summary>
internal sealed class MemoryLocatorConverter : JsonConverter<MemoryLocator>
{
    /// <inheritdoc/>
    public override MemoryLocator Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.StartArray)
        {
            throw new JsonException(SR.LocatorHasSteps);
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException(SR.LocatorNotObject);
        }

        List<(string Name, IScanStep<IMemory>[] Steps)> routes = [];
        HashSet<string> names = [with(StringComparer.Ordinal)];

        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            string name = reader.GetString()!;
            _ = reader.Read();

            // Routes are logged by name and an error includes the name of the route that failed, so names are unique.
            if (!names.Add(name))
            {
                throw new JsonException(SR.FormatRouteNameDuplicate(name));
            }

            routes.Add((name, ReadRoute(ref reader, name)));
        }

        if (routes.Count == 0)
        {
            throw new JsonException(SR.LocatorNeedsRoute);
        }

        return new MemoryLocator([.. routes]);
    }

    /// <summary>
    ///     Throws, because a locator can't be written to JSON.
    /// </summary>
    /// <exception cref="NotSupportedException">
    ///     Always.
    /// </exception>
    public override void Write(Utf8JsonWriter writer, MemoryLocator value, JsonSerializerOptions options)
    {
        throw new NotSupportedException(SR.LocatorNotWritable);
    }

    private static IScanStep<IMemory>[] ReadRoute(ref Utf8JsonReader reader, string name)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new JsonException(SR.FormatRouteNotArray(name));
        }

        List<IScanStep<IMemory>> steps = [];

        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            var step = ReadStep(ref reader, name, out bool ignoresPosition);

            // A whole-module search and an export ignore the address before them, so they only run first.
            if (steps.Count > 0 && ignoresPosition)
            {
                throw new JsonException(SR.FormatRouteStepNotFirst(steps.Count + 1, name));
            }

            steps.Add(step);
        }

        if (steps.Count == 0)
        {
            throw new JsonException(SR.FormatRouteNeedsStep(name));
        }

        return [.. steps];
    }

    private static IScanStep<IMemory> ReadStep(ref Utf8JsonReader reader, string routeName, out bool ignoresPosition)
    {
        try
        {
            return RouteStepReader.Read(ref reader, out ignoresPosition);
        }
        catch (JsonException ex)
        {
            throw new JsonException(SR.FormatRouteInvalid(routeName, ex.Message), ex);
        }
    }
}
