using System.Buffers;
using System.Text;
using System.Text.Json;
using Anela.Heblo.Application.Features.Reporting.Contracts;
using FluentAssertions;
using Xunit;

namespace Anela.Heblo.Tests.Features.Reporting;

public class LenientStringJsonConverterTests
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    private static string? ReadScalar(string json)
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
        reader.Read();
        return new LenientStringJsonConverter().Read(ref reader, typeof(string), Options);
    }

    private static List<string>? ReadList(string json)
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
        reader.Read();
        return new LenientStringListJsonConverter().Read(ref reader, typeof(List<string>), Options);
    }

    private static string Write(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
            write(writer);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    [Fact]
    public void String_token_is_returned_as_is()
    {
        ReadScalar("\"abc\"").Should().Be("abc");
    }

    [Theory]
    [InlineData("100", "100")]
    [InlineData("-3.25", "-3.25")]
    [InlineData("1e10", "1e10")]
    [InlineData("12345678901234567890123456789", "12345678901234567890123456789")]
    public void Number_token_from_contiguous_buffer_returns_raw_text(string json, string expected)
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
        reader.Read();
        reader.HasValueSequence.Should().BeFalse();

        new LenientStringJsonConverter().Read(ref reader, typeof(string), Options).Should().Be(expected);
    }

    [Fact]
    public void Number_token_split_across_buffer_segments_returns_raw_text()
    {
        const string number = "123456789012345678901234567890.125";
        var bytes = Encoding.UTF8.GetBytes(number);
        var sequence = BuildSegmentedSequence(bytes[..10], bytes[10..20], bytes[20..]);

        var reader = new Utf8JsonReader(sequence, isFinalBlock: true, state: default);
        reader.Read();

        reader.TokenType.Should().Be(JsonTokenType.Number);
        reader.HasValueSequence.Should().BeTrue();
        new LenientStringJsonConverter().Read(ref reader, typeof(string), Options).Should().Be(number);
    }

    [Theory]
    [InlineData("true", "true")]
    [InlineData("false", "false")]
    public void Boolean_tokens_return_lowercase_text(string json, string expected)
    {
        ReadScalar(json).Should().Be(expected);
    }

    [Fact]
    public void Null_token_returns_null()
    {
        ReadScalar("null").Should().BeNull();
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    public void Unsupported_token_throws_JsonException(string json)
    {
        var act = () => ReadScalar(json);

        act.Should().Throw<JsonException>().WithMessage("Expected a string, number or boolean*");
    }

    [Fact]
    public void Write_always_emits_a_json_string()
    {
        Write(w => new LenientStringJsonConverter().Write(w, "100", Options)).Should().Be("\"100\"");
    }

    [Fact]
    public void List_read_converts_mixed_item_types_to_strings()
    {
        ReadList("""["a", 42, -1.5, true, false]""").Should().Equal("a", "42", "-1.5", "true", "false");
    }

    [Fact]
    public void List_read_of_empty_array_returns_empty_list()
    {
        ReadList("[]").Should().BeEmpty();
    }

    [Fact]
    public void List_read_of_null_returns_null()
    {
        ReadList("null").Should().BeNull();
    }

    [Fact]
    public void List_read_of_non_array_throws_JsonException()
    {
        var act = () => ReadList("\"a\"");

        act.Should().Throw<JsonException>().WithMessage("Expected an array*");
    }

    [Fact]
    public void List_read_with_unsupported_item_throws_JsonException()
    {
        var act = () => ReadList("""["a", {}]""");

        act.Should().Throw<JsonException>();
    }

    [Fact]
    public void List_write_emits_string_array_that_round_trips()
    {
        var json = Write(w =>
            new LenientStringListJsonConverter().Write(w, ["a", "42", "true"], Options));

        json.Should().Be("""["a","42","true"]""");
        ReadList(json).Should().Equal("a", "42", "true");
    }

    [Fact]
    public void List_write_of_empty_list_emits_empty_array()
    {
        Write(w => new LenientStringListJsonConverter().Write(w, [], Options)).Should().Be("[]");
    }

    private static ReadOnlySequence<byte> BuildSegmentedSequence(params byte[][] chunks)
    {
        var first = new Segment(chunks[0], 0);
        var last = first;
        foreach (var chunk in chunks.Skip(1))
            last = last.Append(chunk);
        return new ReadOnlySequence<byte>(first, 0, last, last.Memory.Length);
    }

    private sealed class Segment : ReadOnlySequenceSegment<byte>
    {
        public Segment(ReadOnlyMemory<byte> memory, long runningIndex)
        {
            Memory = memory;
            RunningIndex = runningIndex;
        }

        public Segment Append(ReadOnlyMemory<byte> memory)
        {
            var next = new Segment(memory, RunningIndex + Memory.Length);
            Next = next;
            return next;
        }
    }
}
