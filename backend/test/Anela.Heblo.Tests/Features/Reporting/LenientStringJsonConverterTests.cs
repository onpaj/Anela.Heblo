using System.Buffers;
using System.Text;
using System.Text.Json;
using Anela.Heblo.Application.Features.Reporting.Contracts;
using FluentAssertions;
using Xunit;

namespace Anela.Heblo.Tests.Features.Reporting;

/// <summary>
/// Drives the lenient converters directly through <see cref="Utf8JsonReader"/> / <see cref="Utf8JsonWriter"/>,
/// including multi-segment input where a number token arrives as a <see cref="ReadOnlySequence{T}"/>.
/// </summary>
public class LenientStringJsonConverterTests
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    private static string? ReadSingle(string json)
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
        reader.Read().Should().BeTrue();
        return new LenientStringJsonConverter().Read(ref reader, typeof(string), Options);
    }

    [Fact]
    public void String_token_is_returned_as_is()
    {
        ReadSingle("\"hello\"").Should().Be("hello");
    }

    [Theory]
    [InlineData("42", "42")]
    [InlineData("-3.14", "-3.14")]
    [InlineData("1e10", "1e10")]
    public void Small_number_is_read_from_value_span_as_raw_text(string json, string expected)
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
        reader.Read().Should().BeTrue();
        reader.HasValueSequence.Should().BeFalse();

        new LenientStringJsonConverter().Read(ref reader, typeof(string), Options).Should().Be(expected);
    }

    [Fact]
    public void Number_split_across_buffer_segments_is_read_from_value_sequence()
    {
        const string number = "123456789012345678901234567890.5";
        var sequence = CreateSegmentedSequence(
            Encoding.UTF8.GetBytes(number[..10]),
            Encoding.UTF8.GetBytes(number[10..20]),
            Encoding.UTF8.GetBytes(number[20..]));

        var reader = new Utf8JsonReader(sequence, isFinalBlock: true, state: default);
        reader.Read().Should().BeTrue();
        reader.TokenType.Should().Be(JsonTokenType.Number);
        reader.HasValueSequence.Should().BeTrue();

        new LenientStringJsonConverter().Read(ref reader, typeof(string), Options).Should().Be(number);
    }

    [Theory]
    [InlineData("true", "true")]
    [InlineData("false", "false")]
    public void Boolean_token_is_returned_as_lowercase_text(string json, string expected)
    {
        ReadSingle(json).Should().Be(expected);
    }

    [Fact]
    public void Null_token_returns_null()
    {
        ReadSingle("null").Should().BeNull();
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    public void Unsupported_token_throws_json_exception(string json)
    {
        var act = () => ReadSingle(json);

        act.Should().Throw<JsonException>().WithMessage("*Expected a string, number or boolean*");
    }

    [Fact]
    public void Write_emits_a_json_string()
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
            new LenientStringJsonConverter().Write(writer, "100", Options);

        Encoding.UTF8.GetString(buffer.WrittenSpan).Should().Be("\"100\"");
    }

    [Fact]
    public void List_read_converts_mixed_item_types_to_strings()
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes("""["a",1,2.5,true,false]"""));
        reader.Read().Should().BeTrue();

        var result = new LenientStringListJsonConverter().Read(ref reader, typeof(List<string>), Options);

        result.Should().Equal("a", "1", "2.5", "true", "false");
        reader.TokenType.Should().Be(JsonTokenType.EndArray);
    }

    [Fact]
    public void List_read_returns_empty_list_for_empty_array()
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes("[]"));
        reader.Read().Should().BeTrue();

        new LenientStringListJsonConverter().Read(ref reader, typeof(List<string>), Options).Should().BeEmpty();
    }

    [Fact]
    public void List_read_returns_null_for_null_token()
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes("null"));
        reader.Read().Should().BeTrue();

        new LenientStringListJsonConverter().Read(ref reader, typeof(List<string>), Options).Should().BeNull();
    }

    [Theory]
    [InlineData("\"a\"")]
    [InlineData("1")]
    [InlineData("{}")]
    public void List_read_throws_for_non_array_token(string json)
    {
        var act = () =>
        {
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
            reader.Read();
            return new LenientStringListJsonConverter().Read(ref reader, typeof(List<string>), Options);
        };

        act.Should().Throw<JsonException>().WithMessage("*Expected an array*");
    }

    [Fact]
    public void List_read_throws_for_nested_object_item()
    {
        var act = () =>
        {
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes("""["a",{}]"""));
            reader.Read();
            return new LenientStringListJsonConverter().Read(ref reader, typeof(List<string>), Options);
        };

        act.Should().Throw<JsonException>();
    }

    [Fact]
    public void List_write_emits_json_string_array()
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
            new LenientStringListJsonConverter().Write(writer, ["a", "1", "true"], Options);

        Encoding.UTF8.GetString(buffer.WrittenSpan).Should().Be("""["a","1","true"]""");
    }

    [Fact]
    public void List_write_then_read_roundtrips()
    {
        var original = new List<string> { "2026-01", "2026.5", "true", "" };
        var converter = new LenientStringListJsonConverter();

        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
            converter.Write(writer, original, Options);

        var reader = new Utf8JsonReader(buffer.WrittenSpan);
        reader.Read().Should().BeTrue();
        converter.Read(ref reader, typeof(List<string>), Options).Should().Equal(original);
    }

    private static ReadOnlySequence<byte> CreateSegmentedSequence(params byte[][] chunks)
    {
        var first = new BufferSegment(chunks[0]);
        var last = first;
        for (var i = 1; i < chunks.Length; i++)
            last = last.Append(chunks[i]);
        return new ReadOnlySequence<byte>(first, 0, last, last.Memory.Length);
    }

    private sealed class BufferSegment : ReadOnlySequenceSegment<byte>
    {
        public BufferSegment(ReadOnlyMemory<byte> memory) => Memory = memory;

        public BufferSegment Append(ReadOnlyMemory<byte> memory)
        {
            var next = new BufferSegment(memory) { RunningIndex = RunningIndex + Memory.Length };
            Next = next;
            return next;
        }
    }
}
