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

    private static string? ReadSingle(Utf8JsonReader reader)
    {
        reader.Read().Should().BeTrue();
        return new LenientStringJsonConverter().Read(ref reader, typeof(string), Options);
    }

    private static string? ReadSingle(string json) =>
        ReadSingle(new Utf8JsonReader(Encoding.UTF8.GetBytes(json)));

    [Fact]
    public void String_token_returns_string()
    {
        ReadSingle("\"abc\"").Should().Be("abc");
    }

    [Theory]
    [InlineData("100", "100")]
    [InlineData("-2026.5", "-2026.5")]
    [InlineData("1e10", "1e10")]
    public void Number_in_single_span_returns_raw_text(string json, string expected)
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
        reader.Read().Should().BeTrue();
        reader.HasValueSequence.Should().BeFalse();

        new LenientStringJsonConverter().Read(ref reader, typeof(string), Options).Should().Be(expected);
    }

    [Fact]
    public void Number_split_across_segments_returns_raw_text_via_value_sequence()
    {
        const string number = "12345678901234567890.123456789";
        var sequence = CreateSegmentedSequence(Encoding.UTF8.GetBytes(number), segmentSize: 4);
        var reader = new Utf8JsonReader(sequence, isFinalBlock: true, state: default);

        reader.Read().Should().BeTrue();
        reader.TokenType.Should().Be(JsonTokenType.Number);
        reader.HasValueSequence.Should().BeTrue();

        new LenientStringJsonConverter().Read(ref reader, typeof(string), Options).Should().Be(number);
    }

    [Theory]
    [InlineData("true", "true")]
    [InlineData("false", "false")]
    public void Boolean_token_returns_lowercase_text(string json, string expected)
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
    public void Write_emits_json_string()
    {
        var options = new JsonSerializerOptions { Converters = { new LenientStringJsonConverter() } };

        JsonSerializer.Serialize("100", options).Should().Be("\"100\"");
    }

    [Fact]
    public void List_read_converts_mixed_items_to_strings()
    {
        var options = new JsonSerializerOptions { Converters = { new LenientStringListJsonConverter() } };

        var result = JsonSerializer.Deserialize<List<string>>("""["a",1,2.5,true,false]""", options);

        result.Should().Equal("a", "1", "2.5", "true", "false");
    }

    [Fact]
    public void List_read_returns_null_for_null_token()
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes("null"));
        reader.Read();

        new LenientStringListJsonConverter().Read(ref reader, typeof(List<string>), Options).Should().BeNull();
    }

    [Fact]
    public void List_read_returns_empty_list_for_empty_array()
    {
        var options = new JsonSerializerOptions { Converters = { new LenientStringListJsonConverter() } };

        JsonSerializer.Deserialize<List<string>>("[]", options).Should().BeEmpty();
    }

    [Fact]
    public void List_read_rejects_non_array()
    {
        var options = new JsonSerializerOptions { Converters = { new LenientStringListJsonConverter() } };

        var act = () => JsonSerializer.Deserialize<List<string>>("\"a\"", options);

        act.Should().Throw<JsonException>().WithMessage("*Expected an array*");
    }

    [Fact]
    public void List_read_rejects_nested_object_item()
    {
        var options = new JsonSerializerOptions { Converters = { new LenientStringListJsonConverter() } };

        var act = () => JsonSerializer.Deserialize<List<string>>("""["a",{}]""", options);

        act.Should().Throw<JsonException>();
    }

    [Fact]
    public void List_write_emits_string_array_and_roundtrips()
    {
        var options = new JsonSerializerOptions { Converters = { new LenientStringListJsonConverter() } };
        var input = new List<string> { "a", "1", "true" };

        var json = JsonSerializer.Serialize(input, options);

        json.Should().Be("""["a","1","true"]""");
        JsonSerializer.Deserialize<List<string>>(json, options).Should().Equal(input);
    }

    private static ReadOnlySequence<byte> CreateSegmentedSequence(byte[] data, int segmentSize)
    {
        Segment? first = null;
        Segment? last = null;
        for (var i = 0; i < data.Length; i += segmentSize)
        {
            var chunk = data.AsMemory(i, Math.Min(segmentSize, data.Length - i));
            if (first is null)
                first = last = new Segment(chunk);
            else
                last = last!.Append(chunk);
        }

        return new ReadOnlySequence<byte>(first!, 0, last!, last!.Memory.Length);
    }

    private sealed class Segment : ReadOnlySequenceSegment<byte>
    {
        public Segment(ReadOnlyMemory<byte> memory) => Memory = memory;

        public Segment Append(ReadOnlyMemory<byte> memory)
        {
            var next = new Segment(memory) { RunningIndex = RunningIndex + Memory.Length };
            Next = next;
            return next;
        }
    }
}
