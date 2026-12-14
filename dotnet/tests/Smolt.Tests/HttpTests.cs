using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Smolt.Tests;

/// <summary>Http requests against a local server.</summary>
public sealed class HttpTests : IDisposable
{
    private readonly WebServer server;

    // For Http.all: how many /wait requests are being answered now, and the most there have been at once.
    private int waiting,
        mostWaiting;

    public HttpTests() =>
        server = WebServer.Start(app =>
        {
            app.MapGet("/wait/{name}", async (string name) =>
            {
                int now = Interlocked.Increment(ref waiting);
                lock (this)
                    mostWaiting = Math.Max(mostWaiting, now);
                await Task.Delay(150);
                Interlocked.Decrement(ref waiting);
                return name;
            });

            // Answers with what it was sent.
            app.Map("/echo", async (HttpContext context) =>
            {
                string body = await new StreamReader(context.Request.Body).ReadToEndAsync();
                return Results.Json(
                    new Dictionary<string, object?>
                    {
                        ["method"] = context.Request.Method,
                        ["query"] = context.Request.QueryString.Value,
                        ["type"] = context.Request.ContentType,
                        ["auth"] = context.Request.Headers.Authorization.ToString(),
                        ["custom"] = context.Request.Headers["X-Custom"].ToString(),
                        ["body"] = body,
                    }
                );
            });
            app.MapGet("/status/{code:int}", (int code) =>
                Results.Text($"status {code}", statusCode: code)
            );
            app.MapGet("/slow", async (HttpContext context) =>
            {
                await Task.Delay(5000, context.RequestAborted);
                return "late";
            });
            app.MapGet("/headers", (HttpContext context) =>
            {
                context.Response.Headers["X-Answer"] = "42";
                return Results.Text("plain", "text/plain");
            });
            app.MapGet("/bytes", () => Results.Bytes(new byte[] { 0, 1, 127, 255 }, "image/png"));
            app.MapGet("/latin1", () =>
                Results.Bytes(
                    new byte[] { 0x63, 0x61, 0x66, 0xE9 },
                    "text/plain; charset=iso-8859-1"
                )
            );
            app.MapGet("/cookies", (HttpContext context) =>
            {
                context.Response.Cookies.Append("info", "B");
                context.Response.Cookies.Append("theme", "dark");
                return "set";
            });
        });

    public void Dispose() => server.Dispose();

    private string[] Output(string source)
    {
        RunResult result = SmoltRunner.RunOnce($"let url = \"{server.Url}\";\n" + source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    private string Error(string source)
    {
        RunResult result = SmoltRunner.RunOnce($"let url = \"{server.Url}\";\n" + source);
        Assert.True(result.HasRuntimeError, "expected a runtime error");
        return result.Errors;
    }

    [Fact]
    public void Get_returns_status_text_and_json()
    {
        Assert.Equal(
            ["200", "true", "GET", "object"],
            Output(
                """
                let response = Http.get(url + "/echo");
                print(response.status);
                print(response.ok);
                print(response.json()["method"]);
                print(type(response));
                """
            )
        );
    }

    [Fact]
    public void Each_method_is_sent()
    {
        Assert.Equal(
            ["POST", "PUT", "PATCH", "DELETE", "OPTIONS"],
            Output(
                """
                print(Http.post(url + "/echo").json()["method"]);
                print(Http.put(url + "/echo").json()["method"]);
                print(Http.patch(url + "/echo").json()["method"]);
                print(Http.delete(url + "/echo").json()["method"]);
                print(Http.request("options", url + "/echo").json()["method"]);
                """
            )
        );
    }

    [Fact]
    public void A_failure_status_is_returned_not_thrown()
    {
        Assert.Equal(
            ["404", "false", "status 404"],
            Output(
                """
                let response = Http.get(url + "/status/404");
                print(response.status);
                print(response.ok);
                print(response.text);
                """
            )
        );
    }

    [Fact]
    public void Json_bodies_are_sent_as_json()
    {
        Assert.Equal(
            ["application/json; charset=utf-8", "{\"name\":\"Ada\",\"tags\":[1,2]}"],
            Output(
                """
                let sent = Http.post(url + "/echo", Map([["json", Map([["name", "Ada"], ["tags", [1, 2]]])]])).json();
                print(sent["type"]);
                print(sent["body"]);
                """
            )
        );
    }

    [Fact]
    public void Forms_and_plain_bodies_are_sent()
    {
        Assert.Equal(
            ["application/x-www-form-urlencoded", "a=1&b=x+y", "text/csv", "1,2"],
            Output(
                """
                let form = Http.post(url + "/echo", Map([["form", Map([["a", 1], ["b", "x y"]])]])).json();
                print(form["type"]);
                print(form["body"]);
                let csv = Http.post(url + "/echo", Map([["body", "1,2"], ["headers", Map([["Content-Type", "text/csv"]])]])).json();
                print(csv["type"]);
                print(csv["body"]);
                """
            )
        );
    }

    [Fact]
    public void Query_headers_and_token_are_sent()
    {
        Assert.Equal(
            ["?page=2&q=a%20b&x=1", "Bearer abc", "yes"],
            Output(
                """
                let options = Map();
                options["query"] = Map([["x", 1]]);
                options["headers"] = Map([["X-Custom", "yes"]]);
                options["token"] = "abc";
                let sent = Http.get(url + "/echo?page=2&q=a%20b", options).json();
                print(sent["query"]);
                print(sent["auth"]);
                print(sent["custom"]);
                """
            )
        );
    }

    [Fact]
    public void Response_headers_are_a_map_by_lower_case_name()
    {
        Assert.Equal(
            ["42", "text/plain"],
            Output(
                """
                let headers = Http.get(url + "/headers").headers;
                print(headers["x-answer"]);
                print(headers["content-type"]);
                """
            )
        );
    }

    [Fact]
    public void A_request_that_takes_too_long_is_an_error()
    {
        Assert.Contains(
            "/slow took longer than 0.2 seconds.",
            Error("""Http.get(url + "/slow", Map([["timeout", 0.2]]));""")
        );
    }

    [Fact]
    public void Mistakes_in_a_request_are_errors()
    {
        Assert.Contains(
            "Http has no option \"header\".",
            Error("""Http.get(url, Map([["header", 1]]));""")
        );
        Assert.Contains(
            "'nowhere' isn't a full http or https URL.",
            Error("""Http.get("nowhere");""")
        );
        Assert.Contains(
            "Give only one of the options json, body",
            Error("""Http.post(url, Map([["json", 1], ["body", "x"]]));""")
        );
        Assert.Contains(
            "Can't reach http://127.0.0.1:1/",
            Error("""Http.get("http://127.0.0.1:1/", Map([["timeout", 5]]));""")
        );
    }

    [Fact]
    public void All_returns_the_responses_in_the_order_asked()
    {
        Assert.Equal(
            ["a b c d", "POST ?x=1", "0"],
            Output(
                """
                let responses = Http.all([url + "/wait/a", url + "/wait/b", url + "/wait/c", url + "/wait/d"])
                print(responses.map((r) => r.text).join(" "))
                let sent = Http.all([{ url: url + "/echo", method: "post", query: { x: 1 } }])[0].json()
                print("${sent["method"]} ${sent["query"]}")
                print(Http.all([]).count())
                """
            )
        );
        Assert.True(mostWaiting > 1, $"the requests weren't sent at once: {mostWaiting}");
    }

    [Fact]
    public void All_keeps_to_the_limit()
    {
        Output("""Http.all(range(5).map((i) => url + "/wait/${i}"), { limit: 2 })""");
        Assert.InRange(mostWaiting, 1, 2);
    }

    [Fact]
    public void All_raises_the_first_failure_once_the_rest_have_finished()
    {
        Assert.Contains(
            "'nowhere' isn't a full http or https URL.",
            Error("""Http.all([url, "nowhere"])""")
        );
        Assert.Contains(
            "Can't reach http://127.0.0.1:1/",
            Error("""Http.all([url + "/wait/a", "http://127.0.0.1:1/"])""")
        );
        Assert.Contains(
            "Each request must be a URL or a map with a \"url\", not 5.",
            Error("Http.all([5])")
        );
        Assert.Contains(
            "The limit must be a whole number from 1 up, not 0.",
            Error("Http.all([], { limit: 0 })")
        );
        Assert.Contains(
            "Http.all has no option \"timeout\".",
            Error("Http.all([], { timeout: 1 })")
        );
        Assert.Contains(
            "Http has no option \"header\".",
            Error("""Http.all([{ url: url, header: 1 }])""")
        );
    }

    [Fact]
    public void Network_errors_can_be_caught()
    {
        Assert.Equal(
            ["caught"],
            Output("""try { Http.get("http://127.0.0.1:1/"); } catch (e) { print("caught"); }""")
        );
    }

    [Fact]
    public void A_response_gives_its_body_as_bytes()
    {
        Assert.Equal(
            ["[0, 1, 127, 255]", "4"],
            Output("let r = Http.get(url + \"/bytes\")\nprint(r.bytes)\nprint(r.bytes.count())")
        );
    }

    [Fact]
    public void Text_is_decoded_with_the_charset_the_response_names()
    {
        Assert.Equal(["café"], Output("print(Http.get(url + \"/latin1\").text)"));
    }

    [Fact]
    public void A_response_gives_the_cookies_it_sets_by_name()
    {
        Assert.Equal(
            ["B", "dark"],
            Output(
                "let c = Http.get(url + \"/cookies\").cookies\nprint(c.info)\nprint(c[\"theme\"])"
            )
        );
    }

    [Fact]
    public void The_auth_option_sends_basic_authentication()
    {
        Assert.Equal(
            ["Basic YWRhOnNlY3JldA=="],
            Output("print(Http.get(url + \"/echo\", { auth: [\"ada\", \"secret\"] }).json().auth)")
        );
    }

    [Fact]
    public void The_auth_option_must_be_a_user_and_a_password()
    {
        Assert.Contains(
            "The auth option must be a list of a user name and a password",
            Error("Http.get(url + \"/echo\", { auth: \"ada\" })")
        );
    }

    [Fact]
    public void Token_and_auth_are_not_both_given()
    {
        Assert.Contains(
            "Give only one of the options token and auth",
            Error("Http.get(url + \"/echo\", { token: \"t\", auth: [\"a\", \"b\"] })")
        );
    }
}
