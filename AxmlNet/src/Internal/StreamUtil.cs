using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AxmlNet.Internal
{
    internal static class StreamUtil
    {
        public static Stream EnsureSeekable(Stream input, bool bufferIfNotSeekable)
        {
            if (input.CanSeek)
                return new NonDisposingStreamWrapper(input);

            if (!bufferIfNotSeekable)
                throw new InvalidOperationException(
                    "Input stream is not seekable and buffering is disabled."
                );

            using var ms = new MemoryStream();
            input.CopyTo(ms);
            ms.Position = 0;
            return ms;
        }

        private sealed class NonDisposingStreamWrapper : Stream
        {
            private readonly Stream _inner;

            public NonDisposingStreamWrapper(Stream inner) => _inner = inner;

            public override bool CanRead => _inner.CanRead;
            public override bool CanSeek => _inner.CanSeek;
            public override bool CanWrite => _inner.CanWrite;
            public override long Length => _inner.Length;
            public override long Position
            {
                get => _inner.Position;
                set => _inner.Position = value;
            }

            public override void Flush() => _inner.Flush();

            public override int Read(byte[] buffer, int offset, int count) =>
                _inner.Read(buffer, offset, count);

            public override long Seek(long offset, SeekOrigin origin) =>
                _inner.Seek(offset, origin);

            public override void SetLength(long value) => _inner.SetLength(value);

            public override void Write(byte[] buffer, int offset, int count) =>
                _inner.Write(buffer, offset, count);

            protected override void Dispose(bool disposing)
            {
                // do not dispose inner
            }
        }
    }
}
