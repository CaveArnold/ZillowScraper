# ZillowScraper
This is a windows app written to call a third party Zillow scraper to capture the current market value of an address for my current home and update in the local database.

## Application Flow

This console application runs a sequential, automated process to fetch property data from a third-party API and synchronize it with a local SQL Server database. The process flow is broken down into the following key steps:

**1. Application Initialization & Logging**
* The application begins by configuring **Serilog**. 
* Logging is set up to write strictly to a daily rolling text file (`zillow_process_test.log`), keeping the console output completely silent.
* A "Process started" event is logged to signal the beginning of execution.

**2. Data Retrieval via API**
* The app establishes an asynchronous HTTP connection using `HttpClient` to the Zillow RapidAPI endpoint.
* Required API keys and host headers are injected into the request.
* Upon a successful response, the full JSON payload is retrieved and logged.

**3. JSON Parsing & Error Handling**
* The application parses the JSON response using `JsonDocument`.
* It specifically navigates the JSON tree to locate and extract the `propertyDetails.price` value as a decimal.
* If the API call fails or the specific JSON path is missing, the application catches the exception, logs the stack trace, and truncates the error message to 256 characters so it can safely be recorded in the database.

**4. Database Synchronization (Upsert)**
* Extracted data (or the error state, if applicable) is passed to the `SaveToDatabaseAsync` method.
* A SQL `MERGE` statement is executed against the `[dbo].[Balances]` table.
* **Version 1.1.0 Logic:** The `MERGE` statement evaluates both the `SequenceID` and the `Balance`. 
    * If a record with the exact same ID and balance already exists, it simply **Updates** the timestamp and error states. 
    * If the balance has changed (or no record exists), it **Inserts** a brand-new record, ensuring historical price changes are tracked.
* The success or failure of the database transaction is logged.

**5. Graceful Shutdown**
* A `finally` block ensures that `Log.CloseAndFlush()` is called, guaranteeing all pending log events are safely written to the text file before the application exits.