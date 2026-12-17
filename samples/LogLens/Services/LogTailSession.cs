using System.Threading.Channels;
using LogLens.Models;

namespace LogLens.Services;

/// <summary>
/// Polls a log file from position 0, cuts complete lines, parses levels and writes batches to a channel.
/// It touches no UI objects; the UI consumer runs on the Avalonia thread and applies the events.
/// </summary>
public sealed class LogTailSession
{
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromMilliseconds(100);
    public const int MaxBatchLines = 256;
    private const int ReadBufferSize = 64 * 1024;

    private readonly string _path;
    private readonly Func<bool> _isPaused;
    private readonly TimeSpan _pollInterval;
    private readonly LineFramer _framer;
    private readonly byte[] _readBuffer = new byte[ReadBufferSize];
    private long _position;
    private long _nextSequence;
    private bool _needsCaughtUp = true;
    private bool _missing;
    private string? _lastError;

    public LogTailSession(
        string path,
        Func<bool> isPaused,
        TimeSpan? pollInterval = null,
        int maxLineChars = LineFramer.DefaultMaxLineChars)
    {
        _path = path;
        _isPaused = isPaused;
        _pollInterval = pollInterval ?? DefaultPollInterval;
        _framer = new LineFramer(maxLineChars);
    }

    public async Task RunAsync(ChannelWriter<LogTailEvent> writer, CancellationToken cancellationToken = default)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                if (!_isPaused())
                {
                    try
                    {
                        if (!File.Exists(_path))
                        {
                            await ReportMissingAsync(writer, cancellationToken).ConfigureAwait(false);
                        }
                        else
                        {
                            await ReadOnceAsync(writer, cancellationToken).ConfigureAwait(false);
                        }
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                    {
                        await ReportMissingAsync(writer, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        await ReportErrorAsync(writer, ex, cancellationToken).ConfigureAwait(false);
                    }
                }

                await Task.Delay(_pollInterval, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            writer.TryComplete();
        }
    }

    private async Task ReadOnceAsync(ChannelWriter<LogTailEvent> writer, CancellationToken cancellationToken)
    {
        if (_missing)
        {
            _missing = false;
            _position = 0;
            _framer.Reset();
            _needsCaughtUp = true;
            await writer.WriteAsync(
                LogTailEvent.ForStatus(LogTailEventKind.Reappeared, "文件重新出现，正在重新读取…"),
                cancellationToken).ConfigureAwait(false);
        }

        await using var stream = new FileStream(
            _path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
            ReadBufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);

        var length = stream.Length;
        if (length < _position)
        {
            _position = 0;
            _framer.Reset();
            _needsCaughtUp = true;
            await writer.WriteAsync(
                LogTailEvent.ForStatus(LogTailEventKind.Truncated, "文件被截断，正在重新读取…"),
                cancellationToken).ConfigureAwait(false);
        }

        var reachedEof = true;
        if (length > _position)
        {
            stream.Seek(_position, SeekOrigin.Begin);
            reachedEof = await ReadToEndAsync(stream, writer, cancellationToken).ConfigureAwait(false);
        }

        if (!reachedEof || _isPaused()) return;

        if (_lastError != null)
        {
            _lastError = null;
            await writer.WriteAsync(
                LogTailEvent.ForStatus(LogTailEventKind.Recovered, "已恢复读取"),
                cancellationToken).ConfigureAwait(false);
        }

        if (_needsCaughtUp)
        {
            _needsCaughtUp = false;
            await writer.WriteAsync(
                LogTailEvent.ForStatus(LogTailEventKind.CaughtUp, "正在跟随"),
                cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<bool> ReadToEndAsync(
        FileStream stream, ChannelWriter<LogTailEvent> writer, CancellationToken cancellationToken)
    {
        var batch = new List<LogLine>(MaxBatchLines);
        while (true)
        {
            if (cancellationToken.IsCancellationRequested) return false;
            if (_isPaused())
            {
                await EmitAsync(writer, batch, cancellationToken).ConfigureAwait(false);
                return false;
            }

            var read = await stream.ReadAsync(_readBuffer.AsMemory(0, _readBuffer.Length), cancellationToken)
                .ConfigureAwait(false);
            if (read == 0) break;

            _position += read;
            var lines = _framer.Feed(_readBuffer.AsSpan(0, read));
            for (var i = 0; i < lines.Count; i++)
            {
                var text = lines[i];
                batch.Add(new LogLine(_nextSequence++, text, LogLevelParser.ParseLevel(text)));
                if (batch.Count >= MaxBatchLines)
                    await EmitAsync(writer, batch, cancellationToken).ConfigureAwait(false);
            }
        }

        await EmitAsync(writer, batch, cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static async Task EmitAsync(
        ChannelWriter<LogTailEvent> writer, List<LogLine> batch, CancellationToken cancellationToken)
    {
        if (batch.Count == 0) return;
        var lines = batch.ToArray();
        batch.Clear();
        await writer.WriteAsync(LogTailEvent.ForLines(lines), cancellationToken).ConfigureAwait(false);
    }

    private async Task ReportMissingAsync(ChannelWriter<LogTailEvent> writer, CancellationToken cancellationToken)
    {
        _lastError = null;
        if (_missing) return;
        _missing = true;
        await writer.WriteAsync(
            LogTailEvent.ForStatus(LogTailEventKind.Missing, "文件不存在，等待重新出现"),
            cancellationToken).ConfigureAwait(false);
    }

    private async Task ReportErrorAsync(
        ChannelWriter<LogTailEvent> writer, Exception exception, CancellationToken cancellationToken)
    {
        var message = exception.Message;
        if (message == _lastError) return;
        _lastError = message;
        await writer.WriteAsync(LogTailEvent.ForError(message), cancellationToken).ConfigureAwait(false);
    }
}
