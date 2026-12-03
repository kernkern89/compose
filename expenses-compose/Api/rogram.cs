using Npgsql;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Connection string not configured");

async Task<NpgsqlConnection> OpenDbAsync()
{
    for (var attempt = 1; attempt <= 15; attempt++)
    {
        try
        {
            var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync();
            return conn;
        }
        catch (Exception) when (attempt < 15)
        {
            await Task.Delay(1000);
        }
    }

    var fallback = new NpgsqlConnection(connectionString);
    await fallback.OpenAsync();
    return fallback;
}

await using (var conn = await OpenDbAsync())
{
    await using var cmd = conn.CreateCommand();
    cmd.CommandText = """
        CREATE TABLE IF NOT EXISTS expenses (
            id SERIAL PRIMARY KEY,
            title VARCHAR(200) NOT NULL,
            amount NUMERIC(12, 2) NOT NULL,
            category VARCHAR(100) NOT NULL,
            spent_at DATE NOT NULL DEFAULT CURRENT_DATE
        );
        """;
    await cmd.ExecuteNonQueryAsync();
}

app.MapGet("/expenses", async () =>
{
    await using var conn = await OpenDbAsync();
    await using var cmd = conn.CreateCommand();
    cmd.CommandText = "SELECT id, title, amount, category, spent_at FROM expenses ORDER BY id;";
    await using var reader = await cmd.ExecuteReaderAsync();

    var items = new List<ExpenseResponse>();
    while (await reader.ReadAsync())
    {
        items.Add(new ExpenseResponse(
            reader.GetInt32(0),
            reader.GetString(1),
            reader.GetDecimal(2),
            reader.GetString(3),
            DateOnly.FromDateTime(reader.GetDateTime(4))
        ));
    }

    return Results.Ok(items);
});

app.MapGet("/expenses/{id:int}", async (int id) =>
{
    await using var conn = await OpenDbAsync();
    await using var cmd = conn.CreateCommand();
    cmd.CommandText = "SELECT id, title, amount, category, spent_at FROM expenses WHERE id = @id;";
    cmd.Parameters.AddWithValue("id", id);

    await using var reader = await cmd.ExecuteReaderAsync();
    if (!await reader.ReadAsync())
    {
        return Results.NotFound();
    }

    var item = new ExpenseResponse(
        reader.GetInt32(0),
        reader.GetString(1),
        reader.GetDecimal(2),
        reader.GetString(3),
        DateOnly.FromDateTime(reader.GetDateTime(4))
    );

    return Results.Ok(item);
});

app.MapPost("/expenses", async (ExpenseInput input) =>
{
    await using var conn = await OpenDbAsync();
    await using var cmd = conn.CreateCommand();
    cmd.CommandText = """
        INSERT INTO expenses (title, amount, category, spent_at)
        VALUES (@title, @amount, @category, @spent_at)
        RETURNING id, title, amount, category, spent_at;
        """;
    cmd.Parameters.AddWithValue("title", input.Title);
    cmd.Parameters.AddWithValue("amount", input.Amount);
    cmd.Parameters.AddWithValue("category", input.Category);
    cmd.Parameters.AddWithValue("spent_at", (input.SpentAt ?? DateOnly.FromDateTime(DateTime.UtcNow)).ToDateTime(TimeOnly.MinValue));

    await using var reader = await cmd.ExecuteReaderAsync();
    await reader.ReadAsync();

    var created = new ExpenseResponse(
        reader.GetInt32(0),
        reader.GetString(1),
        reader.GetDecimal(2),
        reader.GetString(3),
        DateOnly.FromDateTime(reader.GetDateTime(4))
    );

    return Results.Created($"/expenses/{created.Id}", created);
});

app.MapPut("/expenses/{id:int}", async (int id, ExpenseInput input) =>
{
    await using var conn = await OpenDbAsync();
    await using var cmd = conn.CreateCommand();
    cmd.CommandText = """
        UPDATE expenses
        SET title = @title, amount = @amount, category = @category, spent_at = @spent_at
        WHERE id = @id
        RETURNING id, title, amount, category, spent_at;
        """;
    cmd.Parameters.AddWithValue("id", id);
    cmd.Parameters.AddWithValue("title", input.Title);
    cmd.Parameters.AddWithValue("amount", input.Amount);
    cmd.Parameters.AddWithValue("category", input.Category);
    cmd.Parameters.AddWithValue("spent_at", (input.SpentAt ?? DateOnly.FromDateTime(DateTime.UtcNow)).ToDateTime(TimeOnly.MinValue));

    await using var reader = await cmd.ExecuteReaderAsync();
    if (!await reader.ReadAsync())
    {
        return Results.NotFound();
    }

    var updated = new ExpenseResponse(
        reader.GetInt32(0),
        reader.GetString(1),
        reader.GetDecimal(2),
        reader.GetString(3),
        DateOnly.FromDateTime(reader.GetDateTime(4))
    );

    return Results.Ok(updated);
});

app.MapDelete("/expenses/{id:int}", async (int id) =>
{
    await using var conn = await OpenDbAsync();
    await using var cmd = conn.CreateCommand();
    cmd.CommandText = "DELETE FROM expenses WHERE id = @id;";
    cmd.Parameters.AddWithValue("id", id);

    var affected = await cmd.ExecuteNonQueryAsync();
    return affected == 0 ? Results.NotFound() : Results.NoContent();
});

app.Run();

record ExpenseInput(string Title, decimal Amount, string Category, DateOnly? SpentAt);
record ExpenseResponse(int Id, string Title, decimal Amount, string Category, DateOnly SpentAt);