using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Npgsql;

static Dictionary<string, string> LoadEnv(string path)
{
    var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    foreach (var line in File.ReadAllLines(path))
    {
        var t = line.Trim();
        if (t.Length == 0 || t.StartsWith('#') || !t.Contains('=')) continue;
        var i = t.IndexOf('=');
        map[t[..i]] = t[(i + 1)..];
    }
    return map;
}

static string RequireIsolated(string? conn)
{
    if (string.IsNullOrWhiteSpace(conn) || !conn.Contains("oyfkgluxjnflnppkijyb", StringComparison.Ordinal))
        throw new Exception("REFUSE not isolated");
    return conn;
}

var root = args.Length > 0 ? args[0] : Directory.GetCurrentDirectory();
var env = LoadEnv(Path.Combine(root, ".env.fr060"));
var api = (env.GetValueOrDefault("EXPO_PUBLIC_API_URL") ?? "http://127.0.0.1:5257").TrimEnd('/');
if (api.Contains("192.168.", StringComparison.Ordinal))
    api = "http://127.0.0.1:5257";

var dietitianEmail = env["FR060_DEMO_DIETITIAN_EMAIL"];
var regularEmail = env["FR060_DEMO_REGULAR_EMAIL"];
var regularPassword = env["FR060_DEMO_REGULAR_PASSWORD"];
var dietitianPassword = env["FR060_DEMO_DIETITIAN_PASSWORD"];
var dietitianId = Guid.Parse(env["FR060_DEMO_DIETITIAN_ID"]);
var regularId = Guid.Parse(env["FR060_DEMO_REGULAR_ID"]);

using var cfg = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(root, "appsettings.Fr060Isolated.json")));
var owner = RequireIsolated(cfg.RootElement.GetProperty("ConnectionStrings").GetProperty("DefaultConnection").GetString());

int openBefore;
await using (var c = new NpgsqlConnection(owner))
{
    await c.OpenAsync();
    await using var cmd = c.CreateCommand();
    cmd.CommandText = @"SELECT COUNT(*)::int FROM public.""DietitianAvailability"" WHERE ""DietitianID""=@d AND ""Status""='Open'";
    cmd.Parameters.AddWithValue("d", dietitianId);
    openBefore = (int)(await cmd.ExecuteScalarAsync())!;
    Console.WriteLine($"OPEN_WINDOWS_BEFORE={openBefore}");
}

using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };

async Task<(int status, JsonDocument doc)> Send(HttpMethod m, string path, object? body, string? bearer)
{
    using var req = new HttpRequestMessage(m, api + "/" + path.TrimStart('/'));
    if (bearer != null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
    if (body != null) req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
    using var resp = await http.SendAsync(req);
    var text = await resp.Content.ReadAsStringAsync();
    Console.WriteLine($"{m.Method} {path} -> {(int)resp.StatusCode}");
    if (!resp.IsSuccessStatusCode)
        Console.WriteLine(text.Length > 240 ? text[..240] : text);
    return ((int)resp.StatusCode, JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text));
}

static string TokenOf(JsonDocument doc) =>
    doc.RootElement.TryGetProperty("accessToken", out var at)
        ? at.GetString()!
        : doc.RootElement.GetProperty("AccessToken").GetString()!;

static Guid GuidProp(JsonElement el, string camel, string pascal) =>
    (el.TryGetProperty(camel, out var a) ? a : el.GetProperty(pascal)).GetGuid();

static string StrProp(JsonElement el, string camel, string pascal) =>
    (el.TryGetProperty(camel, out var a) ? a : el.GetProperty(pascal)).GetString()!;

static JsonElement ArrProp(JsonElement el, string camel, string pascal) =>
    el.TryGetProperty(camel, out var a) ? a : el.GetProperty(pascal);

var (s0, signIn) = await Send(HttpMethod.Post, "api/auth/signin", new { email = regularEmail, password = regularPassword }, null);
if (s0 != 200) { Console.WriteLine("SIGNIN_FAIL"); return 1; }
var token = TokenOf(signIn);

// Clean up any leftover PendingDeposit appointments from prior failed runs.
{
    var (smine, mineDoc) = await Send(HttpMethod.Get, "api/account/appointments", null, token);
    if (smine == 200)
    {
        var pendingMineItems = ArrProp(mineDoc.RootElement, "items", "Items");
        foreach (var item in pendingMineItems.EnumerateArray())
        {
            var st = StrProp(item, "status", "Status");
            if (string.Equals(st, "PendingDeposit", StringComparison.Ordinal))
            {
                var apptId = GuidProp(item, "appointmentId", "AppointmentId");
                await Send(HttpMethod.Post, $"api/account/appointments/{apptId:D}/cancel", null, token);
            }
        }
    }
}

var (sb, bookable) = await Send(HttpMethod.Get, $"api/account/appointments/bookable?dietitianId={dietitianId:D}&mode=Online", null, token);
if (sb != 200) { Console.WriteLine("BOOKABLE_FAIL"); return 2; }
var items = ArrProp(bookable.RootElement, "items", "Items");
if (items.GetArrayLength() == 0) { Console.WriteLine("NO_BOOKABLE_SLOTS"); return 3; }
var first = items[0];
var availabilityId = GuidProp(first, "availabilityId", "AvailabilityId");
Console.WriteLine($"BOOKABLE_COUNT={items.GetArrayLength()} FIRST={availabilityId}");

var (sc, created) = await Send(HttpMethod.Post, "api/account/appointments", new
{
    dietitianId,
    availabilityId,
    mode = "Online",
    idempotencyKey = $"fr063-verify-{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}"
}, token);
if (sc != 200) { Console.WriteLine("CREATE_FAIL"); return 4; }
var appointmentId = GuidProp(created.RootElement, "appointmentId", "AppointmentId");
var status = StrProp(created.RootElement, "status", "Status");
Console.WriteLine($"CREATED {appointmentId} status={status}");

var (sp, paid) = await Send(HttpMethod.Post, $"api/account/appointments/{appointmentId:D}/deposit", new
{
    method = "Card",
    isolatedTestSettle = true
}, token);
if (sp != 200) { Console.WriteLine("PAY_FAIL"); return 5; }
var paidStatus = StrProp(paid.RootElement, "status", "Status");
var isolated = (paid.RootElement.TryGetProperty("isolatedTestDeposit", out var itd) && itd.GetBoolean())
    || (paid.RootElement.TryGetProperty("IsolatedTestDeposit", out var itd2) && itd2.GetBoolean());
Console.WriteLine($"PAID status={paidStatus} isolatedTest={isolated}");

var (sb2, bookableAfter) = await Send(HttpMethod.Get, $"api/account/appointments/bookable?dietitianId={dietitianId:D}&mode=Online", null, token);
var afterItems = ArrProp(bookableAfter.RootElement, "items", "Items");
var stillListed = false;
foreach (var item in afterItems.EnumerateArray())
{
    var id = GuidProp(item, "availabilityId", "AvailabilityId");
    if (id == availabilityId) stillListed = true;
}
Console.WriteLine($"SLOT_STILL_BOOKABLE={stillListed}");

var (sm, mine) = await Send(HttpMethod.Get, "api/account/appointments", null, token);
var mineItems = ArrProp(mine.RootElement, "items", "Items");
var foundMine = false;
foreach (var item in mineItems.EnumerateArray())
{
    var id = GuidProp(item, "appointmentId", "AppointmentId");
    if (id == appointmentId) foundMine = true;
}
Console.WriteLine($"USER_SEES_BOOKING={foundMine}");

var (sd, dSign) = await Send(HttpMethod.Post, "api/auth/signin", new { email = dietitianEmail, password = dietitianPassword }, null);
if (sd != 200) { Console.WriteLine("DIETITIAN_SIGNIN_FAIL"); return 7; }
var dToken = TokenOf(dSign);
var (sdet, detail) = await Send(HttpMethod.Get, $"api/account/clients/{regularId:D}", null, dToken);
Console.WriteLine($"FR061_DETAIL status={sdet}");
var fr061Sees = false;
var apptCount = 0;
if (sdet == 200)
{
    var appts = ArrProp(detail.RootElement, "appointments", "Appointments");
    apptCount = appts.GetArrayLength();
    foreach (var item in appts.EnumerateArray())
    {
        var id = GuidProp(item, "appointmentId", "AppointmentId");
        if (id == appointmentId) fr061Sees = true;
    }
}
Console.WriteLine($"FR061_SEES_NEW_APPOINTMENT={fr061Sees}");
Console.WriteLine($"FR061_APPOINTMENT_COUNT={apptCount}");

await using (var c = new NpgsqlConnection(owner))
{
    await c.OpenAsync();
    await using var cmd = c.CreateCommand();
    cmd.CommandText = @"SELECT COUNT(*)::int FROM public.""DietitianAvailability"" WHERE ""DietitianID""=@d AND ""Status""='Open'";
    cmd.Parameters.AddWithValue("d", dietitianId);
    Console.WriteLine($"OPEN_WINDOWS_AFTER={await cmd.ExecuteScalarAsync()}");
}

var ok = sp == 200 && paidStatus == "Booked" && isolated && !stillListed && foundMine && openBefore >= 1;
Console.WriteLine(ok ? "ISOLATED_FR063_PASS" : "ISOLATED_FR063_FAIL");
return ok ? 0 : 6;
