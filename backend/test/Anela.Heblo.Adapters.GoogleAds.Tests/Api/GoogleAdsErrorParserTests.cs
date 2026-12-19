using Anela.Heblo.Adapters.GoogleAds.Api;
using FluentAssertions;

namespace Anela.Heblo.Adapters.GoogleAds.Tests.Api;

public sealed class GoogleAdsErrorParserTests
{
    [Fact]
    public void reads_the_first_google_ads_failure_as_category_and_code()
    {
        const string body = """
            {"error":{"code":403,"message":"The caller does not have permission","status":"PERMISSION_DENIED",
              "details":[{"@type":"type.googleapis.com/google.ads.googleads.v25.errors.GoogleAdsFailure",
                "errors":[{"errorCode":{"authorizationError":"CLOUD_PROJECT_NOT_APPROVED_FOR_PRODUCTION"},
                           "message":"The Google Cloud project is only approved for use with test accounts."}],
                "requestId":"req-123"}]}}
            """;

        var error = GoogleAdsErrorParser.Parse(body);

        error.ErrorCode.Should().Be("authorizationError.CLOUD_PROJECT_NOT_APPROVED_FOR_PRODUCTION");
        error.Message.Should().Be("The Google Cloud project is only approved for use with test accounts.");
        error.RequestId.Should().Be("req-123");
    }

    [Fact]
    public void falls_back_to_the_error_info_reason_when_there_is_no_google_ads_failure()
    {
        const string body = """
            {"error":{"code":403,"message":"Google Ads API has not been used in project 42","status":"PERMISSION_DENIED",
              "details":[{"@type":"type.googleapis.com/google.rpc.ErrorInfo","reason":"SERVICE_DISABLED"}]}}
            """;

        GoogleAdsErrorParser.Parse(body).ErrorCode.Should().Be("errorInfo.SERVICE_DISABLED");
    }

    [Fact]
    public void falls_back_to_the_status_and_survives_non_json()
    {
        GoogleAdsErrorParser.Parse("""{"error":{"code":503,"message":"busy","status":"UNAVAILABLE"}}""")
            .ErrorCode.Should().Be("status.UNAVAILABLE");

        var html = GoogleAdsErrorParser.Parse("<html>Bad Gateway</html>");
        html.ErrorCode.Should().BeNull();
        html.Message.Should().Be("<html>Bad Gateway</html>");
    }

    [Fact]
    public void google_ads_failure_wins_over_error_info_reason_and_status()
    {
        const string body = """
            {"error":{"code":403,"message":"envelope message","status":"UNAVAILABLE",
              "details":[{"@type":"type.googleapis.com/google.rpc.ErrorInfo","reason":"SERVICE_DISABLED"},
                         {"@type":"type.googleapis.com/google.ads.googleads.v25.errors.GoogleAdsFailure",
                          "errors":[{"errorCode":{"authorizationError":"USER_PERMISSION_DENIED"},
                                     "message":"User doesn't have permission to access customer."}]}]}}
            """;

        var error = GoogleAdsErrorParser.Parse(body);

        error.ErrorCode.Should().Be("authorizationError.USER_PERMISSION_DENIED");
        error.Message.Should().Be("User doesn't have permission to access customer.");
    }

    [Fact]
    public void error_info_reason_wins_over_status()
    {
        const string body = """
            {"error":{"code":503,"message":"busy","status":"UNAVAILABLE",
              "details":[{"reason":"RATE_LIMIT_EXCEEDED"}]}}
            """;

        var error = GoogleAdsErrorParser.Parse(body);

        error.ErrorCode.Should().Be("errorInfo.RATE_LIMIT_EXCEEDED");
        error.Message.Should().Be("busy");
    }

    [Fact]
    public void empty_failure_errors_array_falls_through_to_the_status()
    {
        const string body = """
            {"error":{"code":503,"message":"busy","status":"UNAVAILABLE",
              "details":[{"@type":"type.googleapis.com/google.ads.googleads.v25.errors.GoogleAdsFailure","errors":[]}]}}
            """;

        GoogleAdsErrorParser.Parse(body).ErrorCode.Should().Be("status.UNAVAILABLE");
    }

    [Fact]
    public void failure_without_its_own_message_uses_the_envelope_message()
    {
        const string body = """
            {"error":{"code":400,"message":"Request contains an invalid argument.",
              "details":[{"errors":[{"errorCode":{"requestError":"INVALID_INPUT"}}]}]}}
            """;

        var error = GoogleAdsErrorParser.Parse(body);

        error.ErrorCode.Should().Be("requestError.INVALID_INPUT");
        error.Message.Should().Be("Request contains an invalid argument.");
    }

    [Theory]
    [InlineData("""{"message":"no error code"}""")]
    [InlineData("""{"errorCode":"authorizationError.USER_PERMISSION_DENIED","message":"no error code"}""")]
    [InlineData("""{"errorCode":{"authorizationError":403},"message":"no error code"}""")]
    [InlineData("""{"errorCode":{},"message":"no error code"}""")]
    public void malformed_failure_error_code_yields_a_null_code_but_keeps_the_failure_message(string failure)
    {
        var body = $$$"""{"error":{"code":403,"message":"envelope","status":"PERMISSION_DENIED","details":[{"errors":[{{{failure}}}]}]}}""";

        var error = GoogleAdsErrorParser.Parse(body);

        error.ErrorCode.Should().BeNull();
        error.Message.Should().Be("no error code");
    }

    [Fact]
    public void reads_the_request_id_from_any_detail_entry()
    {
        const string body = """
            {"error":{"code":403,"message":"denied","status":"PERMISSION_DENIED",
              "details":[{"reason":"ACCESS_DENIED"},{"requestId":"req-456"}]}}
            """;

        var error = GoogleAdsErrorParser.Parse(body);

        error.ErrorCode.Should().Be("errorInfo.ACCESS_DENIED");
        error.RequestId.Should().Be("req-456");
    }

    [Theory]
    [InlineData("""{"error":{"code":500,"message":"Internal error","details":[]}}""")]
    [InlineData("""{"error":{"code":500,"message":"Internal error"}}""")]
    [InlineData("""{"error":{"code":500,"message":"Internal error","details":"not-an-array","status":42}}""")]
    [InlineData("""{"error":{"code":500,"message":"Internal error","details":["string-detail",7,{"reason":5}]}}""")]
    public void envelope_without_failure_reason_or_status_yields_a_null_code_with_the_message(string body)
    {
        var error = GoogleAdsErrorParser.Parse(body);

        error.ErrorCode.Should().BeNull();
        error.Message.Should().Be("Internal error");
        error.RequestId.Should().BeNull();
    }

    [Fact]
    public void envelope_without_a_message_yields_an_empty_message()
    {
        var error = GoogleAdsErrorParser.Parse("""{"error":{"code":503,"status":"UNAVAILABLE"}}""");

        error.ErrorCode.Should().Be("status.UNAVAILABLE");
        error.Message.Should().BeEmpty();
    }

    [Theory]
    [InlineData("""[{"error":{"status":"UNAVAILABLE"}}]""")]
    [InlineData("""{"error":"UNAVAILABLE"}""")]
    [InlineData("""{"status":"UNAVAILABLE"}""")]
    [InlineData("\"just a string\"")]
    public void json_without_an_error_object_falls_back_to_the_raw_body(string body)
    {
        var error = GoogleAdsErrorParser.Parse(body);

        error.ErrorCode.Should().BeNull();
        error.Message.Should().Be(body);
        error.RequestId.Should().BeNull();
    }

    [Fact]
    public void empty_body_falls_back_to_an_empty_message()
    {
        var error = GoogleAdsErrorParser.Parse(string.Empty);

        error.ErrorCode.Should().BeNull();
        error.Message.Should().BeEmpty();
    }

    [Fact]
    public void non_json_body_longer_than_300_chars_is_truncated_to_exactly_300()
    {
        var body = "<html>" + new string('x', 400) + "</html>";

        var error = GoogleAdsErrorParser.Parse(body);

        error.ErrorCode.Should().BeNull();
        error.Message.Should().HaveLength(300);
        error.Message.Should().Be(body[..300]);
    }

    [Fact]
    public void non_json_body_of_exactly_300_chars_passes_through_untruncated()
    {
        var body = new string('y', 300);

        GoogleAdsErrorParser.Parse(body).Message.Should().Be(body);
    }

    [Fact]
    public void json_body_without_an_error_object_is_also_truncated()
    {
        var body = $$"""{"padding":"{{new string('z', 400)}}"}""";

        GoogleAdsErrorParser.Parse(body).Message.Should().Be(body[..300]);
    }
}
