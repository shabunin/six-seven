using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Security;
using System.ServiceModel.Channels;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace System.ServiceModel
{
    /// <summary>
    /// One connection over a pipe or TCP, as the open specification MC-NMF describes it: first the caller says whom he wants and how he
    /// writes, then messages go to and fro, each with its length in front.
    /// </summary>
    /// <param name="find">Who answers for the address that the caller wants.</param>
    internal sealed class Connection(Stream stream, Func<Uri, OverStream?> find, CancellationToken cancel)
    {
        private enum Record : byte { Version, Mode, Via, KnownEncoding, OtherEncoding, Unsized, Sized, End, Fault, Upgrade, UpgradeAnswer, PreambleAnswer, PreambleEnd }

        private static readonly BufferManager Buffers = BufferManager.CreateBufferManager(1 << 20, 1 << 16);
        private const string Faults = "http://schemas.microsoft.com/ws/2006/05/framing/faults/";
        private readonly SemaphoreSlim _writing = new(1, 1);
        private Stream _stream = stream;

        private sealed class Refused(string fault) : Exception { public string Fault => fault; }

        public async Task Serve()
        {
            // The caller may keep the connection for later.
            try { while (await One().ConfigureAwait(false)) { } }
            catch (Refused r)
            {
                var text = Encoding.UTF8.GetBytes(Faults + r.Fault);
                // Closed at once, the caller would not get it: there may be something from it that nobody has read yet.
                using var soon = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                soon.CancelAfter(TimeSpan.FromSeconds(5));
                try
                {
                    await _stream.WriteAsync((byte[])[(byte)Record.Fault, .. Length(text.Length), .. text], soon.Token).ConfigureAwait(false);
                    var rest = new byte[256];
                    while (await _stream.ReadAsync(rest, soon.Token).ConfigureAwait(false) > 0) { }
                }
                catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException) { }
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException or EndOfStreamException) { }
            finally { await _stream.DisposeAsync().ConfigureAwait(false); }
        }

        private async Task<bool> One()
        {
            byte mode = 0;
            OverStream? to = null;
            string? encoding = null;
            while (true)
            {
                var first = new byte[1];
                if (await _stream.ReadAsync(first, cancel).ConfigureAwait(false) == 0) return false;
                switch ((Record)first[0])
                {
                    case Record.Version:
                        if (await Byte() != 1) throw new Refused("UnsupportedVersion");
                        await Byte();
                        break;
                    case Record.Mode: mode = await Byte(); break;
                    case Record.Via:
                        to = Uri.TryCreate(await Text(2048), UriKind.Absolute, out var via) ? find(via) : null;
                        if (to == null) throw new Refused("EndpointNotFound");
                        break;
                    case Record.KnownEncoding:
                        encoding = await Byte() switch
                        {
                            0 => "text/xml; charset=utf-8", 1 => "text/xml; charset=utf-16", 2 => "text/xml; charset=unicodeLE",
                            3 => "application/soap+xml; charset=utf-8", 4 => "application/soap+xml; charset=utf-16", 5 => "application/soap+xml; charset=unicodeLE",
                            7 => "application/soap+msbin1", 8 => "application/soap+msbinsession1", _ => throw new Refused("ContentTypeInvalid"),
                        };
                        break;
                    case Record.OtherEncoding: encoding = await Text(256); break;
                    case Record.Upgrade:
                        if (await Text(256) != "application/negotiate" || to?.Protection is not { } protection) throw new Refused("UpgradeInvalid");
                        await Write([(byte)Record.UpgradeAnswer]);
                        var safe = new NegotiateStream(_stream);
                        _stream = safe;
                        await safe.AuthenticateAsServerAsync(CredentialCache.DefaultNetworkCredentials, null, protection, System.Security.Principal.TokenImpersonationLevel.Identification).ConfigureAwait(false);
                        break;
                    case Record.PreambleEnd:
                        if (to == null || encoding == null) throw new Refused("InvalidRecordSequence");
                        if (to.Protection != null && _stream is not NegotiateStream) throw new Refused("UpgradeInvalid");
                        var encoder = mode == 2 ? to.Encoders.CreateSessionEncoder() : to.Encoders.Encoder;
                        if (!encoder.IsContentTypeSupported(encoding)) throw new Refused("ContentTypeInvalid");
                        await Write([(byte)Record.PreambleAnswer]);
                        switch (mode)
                        {
                            case 1: await Once(to, encoder, encoding); break;
                            case 2: await Many(to, encoder, encoding, true); break;
                            case 3: await Many(to, encoder, encoding, false); break;
                            default: throw new Refused("UnsupportedMode");
                        }
                        return _stream is not NegotiateStream;
                    default: throw new Refused("InvalidRecordSequence");
                }
            }
        }

        // ------------------------------------------------------------ messages

        /// <summary>A session: both sides keep in mind the names that came before, so messages have to be read and written one after the other.</summary>
        private async Task Many(OverStream to, MessageEncoder encoder, string encoding, bool isAnswered)
        {
            using var session = new Session();
            var running = new List<Task>();
            var isOver = false;
            while (true)
            {
                var kind = (Record)await Byte();
                if (kind == Record.End) break;
                if (kind != Record.Sized) throw new Refused("InvalidRecordSequence");
                var size = await Number();
                if (size > to.Most) throw new Refused("MaxMessageSizeExceededFault");
                var buffer = Buffers.TakeBuffer(size);
                await _stream.ReadExactlyAsync(buffer.AsMemory(0, size), cancel).ConfigureAwait(false);
                var request = encoder.ReadMessage(new ArraySegment<byte>(buffer, 0, size), Buffers, encoding);
                running.RemoveAll(t => t.IsCompleted);
                running.Add(Answer(request));
            }
            await Task.WhenAll(running).ConfigureAwait(false);
            if (isOver) return;
            await Write([(byte)Record.End]);

            async Task Answer(Message request)
            {
                using (request)
                {
                    var outcome = await to.Operations.Answer(request, null, session).ConfigureAwait(false);
                    using var reply = outcome.Reply;
                    if (isOver) return;
                    if (reply == null || !isAnswered) { if (outcome.IsOver) await Leave(); return; }
                    await _writing.WaitAsync(cancel).ConfigureAwait(false);
                    try
                    {
                        var all = encoder.WriteMessage(reply, int.MaxValue, Buffers, 0);
                        await _stream.WriteAsync((byte[])[(byte)Record.Sized, .. Length(all.Count), .. all], cancel).ConfigureAwait(false);
                        Buffers.ReturnBuffer(all.Array!);
                        if (outcome.IsOver) await Leave();
                    }
                    finally { _writing.Release(); }
                }
            }

            // Without the usual goodbye: by this the caller knows that something was wrong.
            async Task Leave() { isOver = true; await _stream.DisposeAsync().ConfigureAwait(false); }
        }

        /// <summary>A question and its answer, without a session.</summary>
        private async Task Once(OverStream to, MessageEncoder encoder, string encoding)
        {
            if ((Record)await Byte() != Record.Unsized) throw new Refused("InvalidRecordSequence");
            var all = new MemoryStream();
            for (int size; (size = await Number()) > 0;)
            {
                if (all.Length + size > to.Most) throw new Refused("MaxMessageSizeExceededFault");
                var part = new byte[size];
                await _stream.ReadExactlyAsync(part, cancel).ConfigureAwait(false);
                all.Write(part);
            }
            all.Position = 0;
            using (var request = encoder.ReadMessage(all, 65536, encoding))
            using (var reply = (await to.Operations.Answer(request, null, null).ConfigureAwait(false)).Reply)
                if (reply != null)
                {
                    var text = new MemoryStream();
                    encoder.WriteMessage(reply, text);
                    await Write([(byte)Record.Unsized, .. Length((int)text.Length), .. text.ToArray(), 0]);
                }
            if ((Record)await Byte() != Record.End) throw new Refused("InvalidRecordSequence");
            await Write([(byte)Record.End]);
        }

        // ------------------------------------------------------------ bytes

        private async Task<byte> Byte()
        {
            var b = new byte[1];
            await _stream.ReadExactlyAsync(b, cancel).ConfigureAwait(false);
            return b[0];
        }

        /// <summary>Seven bits in each byte, the lowest first.</summary>
        private async Task<int> Number()
        {
            var n = 0;
            for (var shift = 0; shift < 35; shift += 7)
            {
                var b = await Byte();
                n |= (b & 0x7F) << shift;
                if (b < 0x80) return n >= 0 ? n : throw new Refused("InvalidEncoding");
            }
            throw new Refused("InvalidEncoding");
        }

        private static byte[] Length(int n)
        {
            var all = new List<byte>();
            for (; n >= 0x80; n >>= 7) all.Add((byte)(n | 0x80));
            all.Add((byte)n);
            return [.. all];
        }

        private async Task<string> Text(int most)
        {
            var size = await Number();
            if (size > most) throw new Refused("ViaTooLong");
            var text = new byte[size];
            await _stream.ReadExactlyAsync(text, cancel).ConfigureAwait(false);
            return Encoding.UTF8.GetString(text);
        }

        private Task Write(byte[] bytes) => _stream.WriteAsync(bytes, cancel).AsTask();
    }
}
