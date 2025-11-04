using Microsoft.Data.SqlClient;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers();
// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapGet("/health", () => Results.Ok("OK"));

app.MapGet("/ready", async context =>
{
    try
    {
        var raw = Environment.GetEnvironmentVariable("ConnectionStrings__Default")
                  ?? context.RequestServices.GetRequiredService<IConfiguration>().GetConnectionString("Default")
                  ?? throw new InvalidOperationException("Missing conn string");

        // Ajoute/Override proprement Encrypt/TrustServerCertificate dans la chaîne (sans passer par csb.Encrypt)
        string connString = raw;

        // Supprime d'éventuels anciens réglages pour éviter les doublons
        connString = System.Text.RegularExpressions.Regex.Replace(connString, "(?i)(;?\\s*Encrypt\\s*=\\s*[^;]+)", "");
        connString = System.Text.RegularExpressions.Regex.Replace(connString, "(?i)(;?\\s*TrustServerCertificate\\s*=\\s*[^;]+)", "");

        // On choisit la voie : chiffrée tolérante (recommandé en .NET 6 + SQL ancien)
        connString += ";Encrypt=True;TrustServerCertificate=True";

        await using var cn = new SqlConnection(connString);
        await cn.OpenAsync();
        await using var cmd = new SqlCommand("SELECT DB_NAME(), @@VERSION", cn);
        await using var r = await cmd.ExecuteReaderAsync();
        await r.ReadAsync();
        var db = r.GetString(0);
        var ver = r.GetString(1);

        context.Response.ContentType = "text/plain";
        await context.Response.WriteAsync($"READY DB={db}\n{ver}");
    }
    catch (Exception ex)
    {
        context.Response.ContentType = "text/plain";
        await context.Response.WriteAsync("NOT READY\n" + ex.ToString());
    }
});

// --- Ack BL très simple ---
app.MapGet("/api/bl/ack", async (string refBl) =>
{
    var cs = app.Configuration.GetConnectionString("Default")
             ?? Environment.GetEnvironmentVariable("ConnectionStrings__Default")
             ?? throw new InvalidOperationException("Connection string manquante.");

    const string sql = @"
            UPDATE F
            SET QfaRemCli = GETDATE()
            FROM tFlashQR F
            INNER JOIN tAffaire A ON A.AffID = F.AffID
            WHERE A.ExpdID = @refBl";

    try
    {
        await using var cn = new SqlConnection(cs);
        await cn.OpenAsync();
        await using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@refBl", refBl);
        var rows = await cmd.ExecuteNonQueryAsync();

        return rows > 0
            ? Results.Ok(new { message = "Réception enregistrée", refBL = refBl, date = DateTime.Now })
            : Results.NotFound(new { message = "BL introuvable", refBL = refBl });
    }
    catch (Exception ex)
    {
        return Results.Problem("Erreur SQL : " + ex.Message);
    }
});

app.MapGet("/bl/ack", async (HttpContext ctx, string refBl) =>
{
    try
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__Default")
                 ?? throw new InvalidOperationException("Missing conn string");

        await using var conn = new SqlConnection(cs);
        await conn.OpenAsync();

        var sql = @"
            UPDATE F
            SET QfaRemCli = getdate()
            FROM tFlashQR F
            INNER JOIN tAffaire A ON A.AffID = F.AffID
            WHERE A.ExpdID = @refBl";

        await using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@refBl", refBl);

        var rows = await cmd.ExecuteNonQueryAsync();
        var ok = rows > 0;

        var html = $@"<!doctype html>
            <html lang=""fr""><meta charset=""utf-8"">
            <meta name=""viewport"" content=""width=device-width,initial-scale=1"">
            <title>Confirmation BL</title>
            <body style=""font-family:system-ui,Segoe UI,Roboto,Arial;margin:0;background:#f6f7f9;"">
              <div style=""max-width:520px;margin:8vh auto;padding:24px;background:#fff;border-radius:16px;
                          box-shadow:0 8px 24px rgba(0,0,0,.08);text-align:center"">
                <div style=""font-size:64px;margin-bottom:12px;color:{(ok ? "#16a34a" : "#dc2626")}"">
                  {(ok ? "✔" : "✖")}
                </div>
                <h1 style=""margin:.2em 0 .3em;font-size:1.45rem"">{(ok ? "Réception enregistrée" : "BL introuvable")}</h1>
                <p>Référence : <b>{System.Net.WebUtility.HtmlEncode(refBl)}</b></p>
                {(ok ? "<p>Merci, votre réception a bien été confirmée.</p>" : "<p>Vérifiez le QR code ou contactez le support.</p>")}
                <p style=""color:#6b7280;margin-top:16px"">RF Contact — " + DateTime.Now.ToString("dd/MM/yyyy HH:mm") + @"</p>
              </div>
            </body></html>";

        return Results.Content(html, "text/html; charset=utf-8");
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"[ACK ERROR] {ex}");
        ctx.Response.StatusCode = 500;
        return Results.Content(
            "<!doctype html><meta charset='utf-8'><title>Erreur</title><h1>Erreur serveur</h1><p>Une erreur est survenue.</p>",
            "text/html; charset=utf-8"
        );
    }
});

app.Run();
