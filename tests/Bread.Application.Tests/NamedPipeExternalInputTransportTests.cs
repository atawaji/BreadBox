namespace Bread.Application.Tests;

using System.IO.Pipes;
using System.Text;
using Bread.Application.Integrations;
using Bread.Integrations.Protocol;

public sealed class NamedPipeExternalInputTransportTests
{
    private static string UniquePipeName() =>
        BreadPipeName.Prefix + Guid.NewGuid().ToString("N")[..16];

    private static CancellationTokenSource NewTimeoutToken() =>
        new(TimeSpan.FromSeconds(5));

    private static async Task<(NamedPipeExternalInputTransport Transport, NamedPipeClientStream Client, IExternalInputConnection Server)> ConnectAsync(
        string pipeName,
        int maxConnections = 4)
    {
        var transport = new NamedPipeExternalInputTransport(pipeName, maxConnections);
        var connectionTcs = new TaskCompletionSource<IExternalInputConnection>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        await transport.StartAsync(
            async (connection, token) =>
            {
                connectionTcs.TrySetResult(connection);
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            },
            CancellationToken.None);

        var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            await client.ConnectAsync(5000);
            var server = await connectionTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
            return (transport, client, server);
        }
        catch
        {
            client.Dispose();
            await transport.StopAsync();
            throw;
        }
    }

    [Fact]
    public async Task RoundTrip_StripsCarriageReturn_KeepsLeftoverLines_AndReturnsNullOnEndOfStream()
    {
        var pipeName = UniquePipeName();
        var (transport, client, server) = await ConnectAsync(pipeName);
        try
        {
            Assert.Equal(pipeName, transport.PipeName);
            Assert.Equal("pipe", server.RemoteLabel);

            await client.WriteAsync(Encoding.UTF8.GetBytes("hello\r\nworld\n\n"));
            await client.FlushAsync();

            using var readCts = NewTimeoutToken();
            Assert.Equal("hello", await server.ReadLineAsync(IntegrationProtocol.MaxLineBytes, readCts.Token));
            Assert.Equal("world", await server.ReadLineAsync(IntegrationProtocol.MaxLineBytes, readCts.Token));
            Assert.Equal(string.Empty, await server.ReadLineAsync(IntegrationProtocol.MaxLineBytes, readCts.Token));

            await server.WriteLineAsync("reply", CancellationToken.None);
            using (var reader = new StreamReader(
                       client,
                       new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                       detectEncodingFromByteOrderMarks: false,
                       bufferSize: 1024,
                       leaveOpen: true))
            using (var clientCts = NewTimeoutToken())
            {
                Assert.Equal("reply", await reader.ReadLineAsync(clientCts.Token));
            }

            client.Dispose();
            using var eofCts = NewTimeoutToken();
            Assert.Null(await server.ReadLineAsync(IntegrationProtocol.MaxLineBytes, eofCts.Token));
        }
        finally
        {
            client.Dispose();
            await transport.StopAsync();
        }
    }

    [Fact]
    public async Task ReadLine_OverBudget_ThrowsIntegrationLineTooLargeException()
    {
        var pipeName = UniquePipeName();
        var (transport, client, server) = await ConnectAsync(pipeName);
        try
        {
            await client.WriteAsync(Encoding.UTF8.GetBytes("0123456789A\n"));
            await client.FlushAsync();

            var exception = await Assert.ThrowsAsync<IntegrationLineTooLargeException>(
                () => server.ReadLineAsync(10, CancellationToken.None));
            Assert.Equal(10, exception.MaxBytes);
        }
        finally
        {
            client.Dispose();
            await transport.StopAsync();
        }
    }

    [Fact]
    public async Task ReadLine_InvalidUtf8_ThrowsInvalidDataException()
    {
        var pipeName = UniquePipeName();
        var (transport, client, server) = await ConnectAsync(pipeName);
        try
        {
            await client.WriteAsync(new byte[] { 0xC3, 0x28, (byte)'\n' });
            await client.FlushAsync();

            await Assert.ThrowsAsync<InvalidDataException>(
                () => server.ReadLineAsync(64, CancellationToken.None));
        }
        finally
        {
            client.Dispose();
            await transport.StopAsync();
        }
    }

    [Fact]
    public async Task StopAsync_ClosesActiveConnections_AndSamePipeNameRestarts()
    {
        var pipeName = UniquePipeName();
        var (transport, client, server) = await ConnectAsync(pipeName);
        try
        {
            await transport.StopAsync();

            var buffer = new byte[16];
            var ended = false;
            try
            {
                var read = await client.ReadAsync(buffer, 0, buffer.Length, CancellationToken.None)
                    .WaitAsync(TimeSpan.FromSeconds(5));
                ended = read == 0;
            }
            catch (IOException)
            {
                ended = true;
            }

            Assert.True(ended);
            await Assert.ThrowsAsync<ObjectDisposedException>(
                () => server.ReadLineAsync(64, CancellationToken.None));
        }
        finally
        {
            client.Dispose();
        }

        var (second, secondClient, secondServer) = await ConnectAsync(pipeName);
        try
        {
            Assert.NotSame(transport, second);
            Assert.NotNull(secondServer);

            await secondClient.WriteAsync(Encoding.UTF8.GetBytes("again\n"));
            await secondClient.FlushAsync();
            using var readCts = NewTimeoutToken();
            Assert.Equal("again", await secondServer.ReadLineAsync(64, readCts.Token));
        }
        finally
        {
            secondClient.Dispose();
            await second.StopAsync();
        }
    }

    [Fact]
    public async Task Start_SecondCall_ThrowsAndStopBeforeStartIsNoOp()
    {
        var transport = new NamedPipeExternalInputTransport(UniquePipeName());
        await transport.StopAsync();

        await transport.StartAsync((_, _) => Task.CompletedTask, CancellationToken.None);
        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => transport.StartAsync((_, _) => Task.CompletedTask, CancellationToken.None));
        }
        finally
        {
            await transport.StopAsync();
        }
    }

    [Fact]
    public void Constructor_ValidatesArguments()
    {
        Assert.Throws<ArgumentException>(() => new NamedPipeExternalInputTransport(" "));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new NamedPipeExternalInputTransport(UniquePipeName(), 0));
    }

    // ---- M6: CRLF boundary at the line budget -------------------------------------------

    [Theory]
    [InlineData(8192, "\n", 8192)]
    [InlineData(8192, "\r\n", 8192)]
    public async Task ReadLine_MaxPayload_WithLfOrCrlf_IsAccepted(int payloadLength, string terminator, int expectedLength)
    {
        var pipeName = UniquePipeName();
        var (transport, client, server) = await ConnectAsync(pipeName);
        try
        {
            var payload = new string('a', payloadLength);
            var bytes = Encoding.UTF8.GetBytes(payload + terminator);
            var writeTask = WriteInBackgroundAsync(client, bytes);
            using var readCts = NewTimeoutToken();

            var line = await server.ReadLineAsync(IntegrationProtocol.MaxLineBytes, readCts.Token);

            Assert.NotNull(line);
            Assert.Equal(expectedLength, line!.Length);
            Assert.Equal(payload, line);
            await writeTask;
        }
        finally
        {
            client.Dispose();
            await transport.StopAsync();
        }
    }

    [Theory]
    [InlineData(8193, "\n")]
    [InlineData(8193, "\r\n")]
    public async Task ReadLine_OverMaxPayload_WithLfOrCrlf_ThrowsIntegrationLineTooLargeException(int payloadLength, string terminator)
    {
        var pipeName = UniquePipeName();
        var (transport, client, server) = await ConnectAsync(pipeName);
        try
        {
            var bytes = Encoding.UTF8.GetBytes(new string('a', payloadLength) + terminator);
            var writeTask = WriteInBackgroundAsync(client, bytes);

            var exception = await Assert.ThrowsAsync<IntegrationLineTooLargeException>(
                () => server.ReadLineAsync(IntegrationProtocol.MaxLineBytes, CancellationToken.None));
            Assert.Equal(IntegrationProtocol.MaxLineBytes, exception.MaxBytes);

            // The connection is unusable after an oversized line; closing it releases the writer.
            client.Dispose();
            await writeTask;
        }
        finally
        {
            client.Dispose();
            await transport.StopAsync();
        }
    }

    // ---- M7: handler pruning ------------------------------------------------------------

    [Fact]
    public async Task Handlers_ArePruned_WhenConnectionsFinish()
    {
        var pipeName = UniquePipeName();
        var transport = new NamedPipeExternalInputTransport(pipeName);
        var captured = new TaskCompletionSource<IExternalInputConnection>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await transport.StartAsync(
            async (connection, _) =>
            {
                captured.TrySetResult(connection);
                await release.Task.ConfigureAwait(false);
            },
            CancellationToken.None);
        try
        {
            Assert.Equal(0, transport.ActiveHandlerCount);
            var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                await client.ConnectAsync(5000);
                await captured.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await WaitUntilAsync(() => transport.ActiveHandlerCount == 1);

                release.TrySetResult();
                await WaitUntilAsync(() => transport.ActiveHandlerCount == 0);
            }
            finally
            {
                client.Dispose();
            }
        }
        finally
        {
            release.TrySetResult();
            await transport.StopAsync();
        }
    }

    // ---- M7/L7: listener re-creation failure raises Faulted and the transport restarts ---

    [Fact]
    public async Task AcceptLoop_ListenerRecreateFailure_RaisesFaultedAndCanRestart()
    {
        var pipeName = UniquePipeName();
        var calls = 0;
        var fail = false;
        var transport = new NamedPipeExternalInputTransport(
            pipeName,
            4,
            (name, instances) =>
            {
                if (Interlocked.Increment(ref calls) > 1 && Volatile.Read(ref fail))
                {
                    throw new IOException("listener recreate failed");
                }

                return new NamedPipeServerStream(
                    name,
                    PipeDirection.InOut,
                    instances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly,
                    inBufferSize: 4096,
                    outBufferSize: 4096);
            });
        var fault = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        transport.Faulted += exception => fault.TrySetResult(exception);
        var firstConnection = new TaskCompletionSource<IExternalInputConnection>(TaskCreationOptions.RunContinuationsAsynchronously);
        await transport.StartAsync(
            async (connection, token) =>
            {
                firstConnection.TrySetResult(connection);
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            },
            CancellationToken.None);

        var client1 = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            Volatile.Write(ref fail, true);
            await client1.ConnectAsync(5000);
            await firstConnection.Task.WaitAsync(TimeSpan.FromSeconds(5));

            var exception = await fault.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.IsType<IOException>(exception);
            Assert.Contains("listener recreate failed", exception.Message, StringComparison.Ordinal);
            await WaitUntilAsync(() => transport.ActiveHandlerCount == 0);
        }
        finally
        {
            client1.Dispose();
        }

        await transport.StopAsync();
        Volatile.Write(ref fail, false);

        var secondConnection = new TaskCompletionSource<IExternalInputConnection>(TaskCreationOptions.RunContinuationsAsynchronously);
        await transport.StartAsync(
            async (connection, token) =>
            {
                secondConnection.TrySetResult(connection);
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            },
            CancellationToken.None);
        var client2 = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            await client2.ConnectAsync(5000);
            var server2 = await secondConnection.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await client2.WriteAsync(Encoding.UTF8.GetBytes("restarted\n"));
            await client2.FlushAsync();
            using var readCts = NewTimeoutToken();
            Assert.Equal("restarted", await server2.ReadLineAsync(64, readCts.Token));
        }
        finally
        {
            client2.Dispose();
            await transport.StopAsync();
        }
    }

    // ---- L3: faulted run's CTS is disposed by Fault/Stop, not leaked until the next start ---

    [Fact]
    public async Task AcceptLoop_ListenerRecreateFailure_StopAndDisposeWithoutRestart_DoesNotThrow()
    {
        var pipeName = UniquePipeName();
        var calls = 0;
        var fail = false;
        var transport = new NamedPipeExternalInputTransport(
            pipeName,
            4,
            (name, instances) =>
            {
                if (Interlocked.Increment(ref calls) > 1 && Volatile.Read(ref fail))
                {
                    throw new IOException("listener recreate failed");
                }

                return new NamedPipeServerStream(
                    name,
                    PipeDirection.InOut,
                    instances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly,
                    inBufferSize: 4096,
                    outBufferSize: 4096);
            });
        var fault = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        transport.Faulted += exception => fault.TrySetResult(exception);
        var firstConnection = new TaskCompletionSource<IExternalInputConnection>(TaskCreationOptions.RunContinuationsAsynchronously);
        await transport.StartAsync(
            async (connection, token) =>
            {
                firstConnection.TrySetResult(connection);
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            },
            CancellationToken.None);

        var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            Volatile.Write(ref fail, true);
            await client.ConnectAsync(5000);
            await firstConnection.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await fault.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await WaitUntilAsync(() => transport.ActiveHandlerCount == 0);
        }
        finally
        {
            client.Dispose();
        }

        // No restart: StopAsync must tolerate the already-disposed run CTS, and a repeated
        // StopAsync stays a no-op.
        await transport.StopAsync();
        await transport.StopAsync();
        Assert.Equal(0, transport.ActiveHandlerCount);
    }

    private static async Task WriteInBackgroundAsync(NamedPipeClientStream client, byte[] bytes)
    {
        try
        {
            await client.WriteAsync(bytes).ConfigureAwait(false);
            await client.FlushAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
        {
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 3000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            if (Environment.TickCount64 >= deadline)
            {
                throw new TimeoutException("Condition was not met in time.");
            }

            await Task.Delay(5).ConfigureAwait(false);
        }
    }
}
