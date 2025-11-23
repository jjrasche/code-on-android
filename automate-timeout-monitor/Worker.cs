using System.Text;
using MailKit.Net.Smtp;
using Microsoft.Data.SqlClient;
using MimeKit;

namespace AutomateTimeoutMonitor;

public class Worker : BackgroundService
{
    private readonly ILogger<Worker> _logger;
    private readonly IConfiguration _configuration;
    private readonly string _stateFilePath;
    private readonly int _checkIntervalSeconds;

    public Worker(ILogger<Worker> logger, IConfiguration configuration)
    {
        _logger = logger;
        _configuration = configuration;
        _stateFilePath = _configuration["TimeoutMonitor:Monitoring:StateFilePath"] ?? @"C:\ServiceData\last_check.txt";
        _checkIntervalSeconds = int.Parse(_configuration["TimeoutMonitor:Monitoring:CheckIntervalSeconds"] ?? "60");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Timeout Monitor Service started");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var lastChecked = GetLastCheckedTime();
                _logger.LogInformation("Checking for timeouts since {LastChecked}", lastChecked);

                var timeoutLogs = await QueryTimeoutLogsAsync(lastChecked, stoppingToken);

                if (timeoutLogs.Any())
                {
                    _logger.LogWarning("Found {Count} timeout entries", timeoutLogs.Count);

                    // Log first few entries for debugging
                    var sampleCount = Math.Min(5, timeoutLogs.Count);
                    _logger.LogInformation("Sample entries (showing {Count} of {Total}):", sampleCount, timeoutLogs.Count);
                    foreach (var log in timeoutLogs.Take(sampleCount))
                    {
                        _logger.LogInformation("  [{StartTime}] {Message}", log.StartTime, log.StopLog.Length > 100 ? log.StopLog.Substring(0, 100) + "..." : log.StopLog);
                    }

                    var emailEnabled = bool.Parse(_configuration["TimeoutMonitor:Email:Enabled"] ?? "true");
                    if (emailEnabled)
                    {
                        _logger.LogInformation("Sending email notification...");
                        await SendEmailAsync(timeoutLogs, stoppingToken);
                    }
                    else
                    {
                        _logger.LogWarning("Email notifications are DISABLED in configuration");
                    }
                }
                else
                {
                    _logger.LogInformation("No timeout entries found");
                }

                SaveLastCheckedTime(DateTime.Now);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in monitoring loop");
            }

            await Task.Delay(TimeSpan.FromSeconds(_checkIntervalSeconds), stoppingToken);
        }
    }

    private DateTime GetLastCheckedTime()
    {
        // Check for test date override in configuration
        var testDateStr = _configuration["TimeoutMonitor:Monitoring:TestStartDate"];
        if (!string.IsNullOrEmpty(testDateStr) && DateTime.TryParse(testDateStr, out var testDate))
        {
            _logger.LogWarning("Using TEST START DATE: {TestDate} - Remove this from config for production!", testDate);
            return testDate;
        }

        if (File.Exists(_stateFilePath))
        {
            var content = File.ReadAllText(_stateFilePath);
            if (DateTime.TryParse(content, out var lastChecked))
            {
                return lastChecked;
            }
        }

        var initialLookback = int.Parse(_configuration["TimeoutMonitor:Monitoring:InitialLookbackHours"] ?? "1");
        return DateTime.Now.AddHours(-initialLookback);
    }

    private void SaveLastCheckedTime(DateTime timestamp)
    {
        var directory = Path.GetDirectoryName(_stateFilePath);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(_stateFilePath, timestamp.ToString("yyyy-MM-dd HH:mm:ss"));
    }

    private async Task<List<(string StopLog, DateTime StartTime)>> QueryTimeoutLogsAsync(DateTime lastChecked, CancellationToken cancellationToken)
    {
        var results = new List<(string StopLog, DateTime StartTime)>();
        var connectionString = _configuration["TimeoutMonitor:SqlServer:ConnectionString"];

        var query = @"
SELECT stopLog, startTime
FROM FormattedLogs
WHERE startTime > @lastChecked
AND (stopLog LIKE '%Workflow Item timed out%'
     OR stopLog LIKE '%Query timed out%'
     OR stopLog LIKE '%The operation has timed out%'
     OR stopLog LIKE '%Workflow ''%'' timed out%')
ORDER BY startTime DESC";

        using var connection = new SqlConnection(connectionString);
        using var command = new SqlCommand(query, connection);
        command.Parameters.AddWithValue("@lastChecked", lastChecked);

        await connection.OpenAsync(cancellationToken);
        using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add((reader.GetString(0), reader.GetDateTime(1)));
        }

        return results;
    }

    private async Task SendEmailAsync(List<(string StopLog, DateTime StartTime)> timeoutLogs, CancellationToken cancellationToken)
    {
        var smtpServer = _configuration["TimeoutMonitor:Email:SmtpServer"];
        var smtpPort = int.Parse(_configuration["TimeoutMonitor:Email:SmtpPort"] ?? "25");
        var fromAddress = _configuration["TimeoutMonitor:Email:FromAddress"];
        var toAddress = _configuration["TimeoutMonitor:Email:ToAddress"];
        var subject = _configuration["TimeoutMonitor:Email:Subject"];

        var body = new StringBuilder();
        body.AppendLine("Timeout Errors Detected:\n");
        body.AppendLine($"{"StartTime",-20} {"Error Message"}");
        body.AppendLine(new string('-', 100));

        foreach (var log in timeoutLogs)
        {
            body.AppendLine($"{log.StartTime:yyyy-MM-dd HH:mm:ss,-20} {log.StopLog}");
        }

        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(fromAddress));
        message.To.Add(MailboxAddress.Parse(toAddress));
        message.Subject = subject;
        message.Body = new TextPart("plain") { Text = body.ToString() };

        using var client = new SmtpClient();

        try
        {
            await client.ConnectAsync(smtpServer, smtpPort, false, cancellationToken);
            await client.SendAsync(message, cancellationToken);
            await client.DisconnectAsync(true, cancellationToken);
            _logger.LogInformation("Email sent successfully to {ToAddress}", toAddress);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send email to {ToAddress} via {SmtpServer}:{SmtpPort}", toAddress, smtpServer, smtpPort);
            throw;
        }
    }
}
