using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace LiquidGlassForPC;

internal sealed class RecordingController : IDisposable
{
    private readonly BlockingCollection<QueuedFrame> queue;
    private readonly Process process;
    private readonly Stream input;
    private readonly Task writerTask;
    private readonly Action<string> log;
    private bool disposed;

    private RecordingController(string outputPath, int frameBytes, Process process, Stream input, BlockingCollection<QueuedFrame> queue, Action<string> log)
    {
        OutputPath = outputPath;
        FrameBytes = frameBytes;
        this.process = process;
        this.input = input;
        this.queue = queue;
        this.log = log;
        writerTask = Task.Run(WriteLoop);
    }

    public string OutputPath { get; }

    public int FrameBytes { get; }

    public int FramesWritten { get; private set; }

    public int FramesDropped { get; private set; }

    public static RecordingController Start(string ffmpegPath, string outputPath, int width, int height, int fps, string encoder, int queueCapacity, Action<string> log)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath) ?? ".");
        int frameBytes = checked(width * height * 4);
        string selectedEncoder = string.IsNullOrWhiteSpace(encoder) ? "mpeg4" : encoder.Trim();
        ProcessStartInfo startInfo = new()
        {
            FileName = ffmpegPath,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };

        string size = $"{width}x{height}";
        List<string> args = new()
        {
            "-y",
            "-f", "rawvideo",
            "-pix_fmt", "bgra",
            "-s", size,
            "-r", fps.ToString(),
            "-i", "-",
            "-an",
            "-c:v", selectedEncoder
        };

        if (selectedEncoder.Equals("libx264", StringComparison.OrdinalIgnoreCase))
        {
            args.AddRange(new[] { "-preset", "veryfast", "-crf", "18" });
        }
        else if (selectedEncoder.Equals("mpeg4", StringComparison.OrdinalIgnoreCase))
        {
            args.AddRange(new[] { "-q:v", "3" });
        }
        else if (selectedEncoder.EndsWith("_mf", StringComparison.OrdinalIgnoreCase))
        {
            args.AddRange(new[] { "-b:v", "12M" });
        }

        args.AddRange(new[] { "-pix_fmt", "yuv420p", outputPath });

        foreach (string arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        Process process = new() { StartInfo = startInfo, EnableRaisingEvents = true };
        process.ErrorDataReceived += (_, e) =>
        {
            if (string.IsNullOrWhiteSpace(e.Data))
            {
                return;
            }

            string line = e.Data.Trim();
            if (!line.StartsWith("frame=", StringComparison.OrdinalIgnoreCase) || line.Contains("error", StringComparison.OrdinalIgnoreCase))
            {
                log("ffmpeg: " + line);
            }
        };

        if (!process.Start())
        {
            process.Dispose();
            throw new InvalidOperationException("ffmpeg process did not start.");
        }

        process.BeginErrorReadLine();
        BlockingCollection<QueuedFrame> queue = new(Math.Max(1, queueCapacity));
        log($"ffmpeg started: {ffmpegPath} encoder={selectedEncoder} {size}@{fps} -> {outputPath}");
        return new RecordingController(outputPath, frameBytes, process, process.StandardInput.BaseStream, queue, log);
    }

    public bool TryWriteFrame(byte[] bgra) => TryWriteFrame(bgra, repeatCount: 1);

    public bool TryWriteFrame(byte[] bgra, int repeatCount)
    {
        if (disposed || queue.IsAddingCompleted)
        {
            RecordDroppedFrame("encoder already stopped");
            return false;
        }

        if (bgra.Length != FrameBytes)
        {
            RecordDroppedFrame($"frame byte-size mismatch got={bgra.Length} expected={FrameBytes}");
            return false;
        }

        if (repeatCount <= 0)
        {
            return true;
        }

        try
        {
            if (queue.TryAdd(new QueuedFrame(bgra, repeatCount)))
            {
                return true;
            }
        }
        catch (InvalidOperationException)
        {
        }

        RecordDroppedFrame("encoder queue full");
        return false;
    }

    private void RecordDroppedFrame(string reason)
    {
        FramesDropped++;
        if (FramesDropped == 1 || FramesDropped % 30 == 0)
        {
            log($"Recording frame dropped by encoder: {reason}; dropped={FramesDropped}");
        }
    }

    private void WriteLoop()
    {
        try
        {
            foreach (QueuedFrame frame in queue.GetConsumingEnumerable())
            {
                for (int i = 0; i < frame.RepeatCount; i++)
                {
                    input.Write(frame.Bgra, 0, frame.Bgra.Length);
                    FramesWritten++;
                }
            }
        }
        catch (Exception ex)
        {
            log("Recording writer failed: " + ex.Message);
        }
        finally
        {
            try
            {
                input.Flush();
            }
            catch
            {
            }

            try
            {
                input.Dispose();
            }
            catch
            {
            }
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        queue.CompleteAdding();
        try
        {
            writerTask.Wait(TimeSpan.FromSeconds(5));
        }
        catch (Exception ex)
        {
            log("Recording writer wait failed: " + ex.Message);
        }

        try
        {
            if (!process.WaitForExit(5000))
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex)
        {
            log("ffmpeg exit wait failed: " + ex.Message);
        }

        queue.Dispose();
        process.Dispose();
    }

    private readonly record struct QueuedFrame(byte[] Bgra, int RepeatCount);
}
