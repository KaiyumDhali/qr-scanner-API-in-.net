using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddCors();

var app = builder.Build();
app.UseCors(policy => policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod());

const string connStr = "Server=localhost;Database=ResortManagement;User Id=sa;Password=@nrb123;Encrypt=False;";

// SCAN Endpoint
app.MapPost("/scan", async (HttpRequest request) =>
{
    var data = await request.ReadFromJsonAsync<TicketScanDto>();
    Console.WriteLine($"POST /scan called with EntryNo={data?.EntryNo} ItemId={data?.ItemId}");

    if (string.IsNullOrWhiteSpace(data?.EntryNo) || string.IsNullOrWhiteSpace(data.ItemId))
        return Results.BadRequest(new { message = "EntryNo and ItemId are required" });

    try
    {
        using var conn = new SqlConnection(connStr);
        await conn.OpenAsync();

        // 1. Check if Item exists for this EntryNo
        var checkItemSql = "SELECT COUNT(*) FROM BillDetails WHERE EntryNo = @entryNo AND ItemId = @itemId";
        using var checkItemCmd = new SqlCommand(checkItemSql, conn);
        checkItemCmd.Parameters.AddWithValue("@entryNo", data.EntryNo);
        checkItemCmd.Parameters.AddWithValue("@itemId", int.Parse(data.ItemId));
        int itemCount = (int)await checkItemCmd.ExecuteScalarAsync();
        if (itemCount == 0)
            return Results.Ok(new { status = "ride_not_found" });

        // 2. Check how many are still unavailed
        var unavailedSql = "SELECT COUNT(*) FROM BillDetails WHERE EntryNo = @entryNo AND ItemId = @itemId AND IsAvailed = 0";
        using var unavailedCmd = new SqlCommand(unavailedSql, conn);
        unavailedCmd.Parameters.AddWithValue("@entryNo", data.EntryNo);
        unavailedCmd.Parameters.AddWithValue("@itemId", int.Parse(data.ItemId));
        int unavailedCount = (int)await unavailedCmd.ExecuteScalarAsync();

        if (unavailedCount == 0)
            return Results.Ok(new { status = "already_availed" });

        // 3. Update only one record
        var updateSql = @"
            UPDATE BillDetails SET IsAvailed = 1
            WHERE Id = (
                SELECT TOP 1 Id FROM BillDetails
                WHERE EntryNo = @entryNo AND ItemId = @itemId AND IsAvailed = 0
                ORDER BY Id
            )
        ";
        using var updateCmd = new SqlCommand(updateSql, conn);
        updateCmd.Parameters.AddWithValue("@entryNo", data.EntryNo);
        updateCmd.Parameters.AddWithValue("@itemId", int.Parse(data.ItemId));
        int updated = await updateCmd.ExecuteNonQueryAsync();

        return Results.Ok(new
        {
            status = "availed",
            updated = updated,
            remaining = unavailedCount - 1
        });
    }
    catch (Exception ex)
    {
        return Results.Problem("Scan error: " + ex.Message);
    }
});

// GET all ride items
app.MapGet("/items", async () =>
{
    Console.WriteLine("GET /items called");
    try
    {
        using var conn = new SqlConnection(connStr);
        await conn.OpenAsync();

        var sql = "SELECT Id, ItemName FROM BilItems ORDER BY ItemName";
        using var cmd = new SqlCommand(sql, conn);
        using var reader = await cmd.ExecuteReaderAsync();

        var items = new List<object>();
        while (await reader.ReadAsync())
        {
            items.Add(new
            {
                itemId = reader.GetInt32(0).ToString(),
                itemName = reader.GetString(1)
            });
        }

        return Results.Ok(items);
    }
    catch (Exception ex)
    {
        return Results.Problem("Failed to load items: " + ex.Message);
    }
});

// GET all ride details for a ticket
app.MapGet("/details", async (HttpRequest request) =>
{
    var entryNo = request.Query["entryNo"].ToString();
    if (string.IsNullOrWhiteSpace(entryNo))
        return Results.BadRequest(new { message = "entryNo is required" });

    try
    {
        using var conn = new SqlConnection(connStr);
        await conn.OpenAsync();

        var sql = @"
            SELECT B.ItemName, D.IsAvailed, D.EntryNo
            FROM BillDetails D
            JOIN BilItems B ON D.ItemId = B.Id
            WHERE D.EntryNo = @entryNo
        ";

        using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@entryNo", entryNo);

        using var reader = await cmd.ExecuteReaderAsync();

        var list = new List<object>();
        while (await reader.ReadAsync())
        {
            list.Add(new
            {
                itemName = reader.GetString(0),
                isAvailed = Convert.ToBoolean(reader.GetInt32(1)),
                entryNo = reader.GetString(2)
            });
        }

        if (list.Count == 0)
            return Results.NotFound(new { message = "Ticket not found." });

        return Results.Ok(list);
    }
    catch (Exception ex)
    {
        return Results.Problem("Failed to load ticket: " + ex.Message);
    }
});

app.MapGet("/", () => "✅ Ticket Scanner API is running.");
 app.Run("http://0.0.0.0:5000");
// app.RunAsService();

// DTO for scan request
record TicketScanDto(
    [property: JsonPropertyName("EntryNo")] string EntryNo,
    [property: JsonPropertyName("ItemId")] string ItemId
);
