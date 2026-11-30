/* 
 * Developer: Cave Arnold
 * AI Assistant: Gemini
 * Date: April 21, 2026
 * Version: 1.1.0
 * 
 * Change:
 *  Version 1.1.0 : Altered to only insert a new record when the balance (price) changes.
 * 
*/

using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Serilog;

namespace ZillowPriceFetcher
{
    class Program
    {
        // Configuration Constants
        private const string ApiUrl = "https://private-zillow.p.rapidapi.com/pro/byaddress?propertyaddress=1948%20Grigio%20Place%2C%20Easton%2C%20PA%2018045";
        private const string RapidApiKey = "RapidAPI Key"; // Replace with your actual RapidAPI Key
        private const string RapidApiHost = "private-zillow.p.rapidapi.com";

        private const string DbConnectionString = @"Server=(localdb)\MSSQLLocalDB;Database=Guyton-Klinger-Withdrawals;Trusted_Connection=True;TrustServerCertificate=True;";

        // Database Constants
        private const string TargetName = "🏡 1948 Grigio Place";
        private const string TargetType = "Home";
        private const string TargetSequenceId = "Zillow";

        static async Task Main(string[] args)
        {
            // Configure Serilog to write strictly to a file, with NO console output.
            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Information()
                .WriteTo.File("zillow_process_test.log", rollingInterval: RollingInterval.Day)
                .CreateLogger();

            try
            {
                Log.Information("Process started.");

                decimal? propertyPrice = null;
                string errorMessage = null;

                // STEP 1: Fetch and parse data from the API
                try
                {
                    Log.Information("Attempting to connect to Zillow RapidAPI endpoint...");
                    using HttpClient client = new HttpClient();
                    client.DefaultRequestHeaders.Add("X-RapidAPI-Key", RapidApiKey);
                    client.DefaultRequestHeaders.Add("X-RapidAPI-Host", RapidApiHost);

                    HttpResponseMessage response = await client.GetAsync(ApiUrl);
                    response.EnsureSuccessStatusCode();

                    string jsonResponse = await response.Content.ReadAsStringAsync();

                    // Log the full JSON response as requested
                    Log.Information("Successfully received response from API. Full JSON payload: {JsonResponse}", jsonResponse);

                    Log.Information("Parsing JSON to extract propertyDetails.price...");
                    using JsonDocument doc = JsonDocument.Parse(jsonResponse);
                    JsonElement root = doc.RootElement;

                    // Extracting the price based on standard Zillow RapidAPI structure
                    if (root.TryGetProperty("propertyDetails", out JsonElement propertyDetails) &&
                        propertyDetails.TryGetProperty("price", out JsonElement priceElement))
                    {
                        propertyPrice = priceElement.GetDecimal();
                        Log.Information("Successfully extracted price: {Price}", propertyPrice);
                    }
                    else
                    {
                        throw new Exception("JSON property 'propertyDetails.price' was not found in the response.");
                    }
                }
                catch (Exception ex)
                {
                    errorMessage = $"API/Parsing Error: {ex.Message}";
                    if (errorMessage.Length > 256) errorMessage = errorMessage.Substring(0, 256); // Truncate to fit DB column

                    Log.Error(ex, "An error occurred while fetching or parsing data from the endpoint.");
                }

                // STEP 2: Update the Database
                Log.Information("Attempting to save records to database Guyton-Klinger-Withdrawals...");
                await SaveToDatabaseAsync(propertyPrice, errorMessage);

                Log.Information("Process completed successfully.");
            }
            catch (Exception ex)
            {
                // Catch-all for absolute catastrophic failures (e.g. Serilog or fatal DB crash)
                Log.Fatal(ex, "A fatal error occurred in the application.");
            }
            finally
            {
                // Ensure all logs are written to the file before exiting
                Log.CloseAndFlush();
            }
        }

        private static async Task SaveToDatabaseAsync(decimal? price, string errorMessage)
        {
            // Compare against the most recent known price only (not every price ever recorded),
            // so a price that returns to an older value is stored as a new record instead of
            // re-stamping the old one. Error rows have a NULL balance and are skipped here.
            string sqlQuery = @"
                DECLARE @LatestID INT, @LatestBalance MONEY;

                SELECT TOP (1) @LatestID = ID, @LatestBalance = Balance
                FROM [dbo].[Balances]
                WHERE SequenceID = @SequenceID AND Balance IS NOT NULL
                ORDER BY LastUpdate DESC, ID DESC;

                -- NULL never compares equal, so the first run and error runs always insert.
                IF @LatestBalance = @Balance
                    UPDATE [dbo].[Balances]
                    SET Type = @Type,
                        Error = @Error,
                        LastUpdate = @LastUpdate
                    WHERE ID = @LatestID;
                ELSE
                    INSERT INTO [dbo].[Balances] (SequenceID, Name, Balance, Type, Error, LastUpdate)
                    VALUES (@SequenceID, @Name, @Balance, @Type, @Error, @LastUpdate);";

            using SqlConnection connection = new SqlConnection(DbConnectionString);
            using SqlCommand command = new SqlCommand(sqlQuery, connection);

            // Add Parameters
            command.Parameters.AddWithValue("@SequenceID", TargetSequenceId);
            command.Parameters.AddWithValue("@Name", TargetName);
            command.Parameters.AddWithValue("@Type", TargetType);
            command.Parameters.AddWithValue("@Balance", price.HasValue ? (object)price.Value : DBNull.Value);
            command.Parameters.AddWithValue("@Error", string.IsNullOrEmpty(errorMessage) ? DBNull.Value : (object)errorMessage);
            command.Parameters.AddWithValue("@LastUpdate", DateTime.Now);

            try
            {
                await connection.OpenAsync();
                int rowsAffected = await command.ExecuteNonQueryAsync();

                if (string.IsNullOrEmpty(errorMessage))
                {
                    Log.Information("Database updated successfully with new balance. Rows affected: {RowsAffected}", rowsAffected);
                }
                else
                {
                    Log.Information("Database updated with API error state. Rows affected: {RowsAffected}", rowsAffected);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to write to the SQL Server database.");
            }
        }
    }
}