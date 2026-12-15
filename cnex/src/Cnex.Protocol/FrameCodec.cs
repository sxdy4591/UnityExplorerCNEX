using System;
using System.IO;
using System.Text;

namespace UnityExplorer.Cnex.Protocol
{
    /// <summary>
    /// Loopback transport framing: 4-byte big-endian unsigned length followed by UTF-8 JSON.
    /// The length is validated before any body allocation. Returns null on a clean EOF.
    /// </summary>
    public static class FrameCodec
    {
        public const int ProtocolVersion = 1;
        public const int MaxFrameBytes = 1024 * 1024;
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        public static string ReadFrame(Stream stream, int maxBytes)
        {
            if (stream == null) throw new ArgumentNullException("stream");
            if (maxBytes < 1) throw new ArgumentOutOfRangeException("maxBytes");

            byte[] header = new byte[4];
            int read = ReadSome(stream, header, 0, header.Length);
            if (read == 0)
                return null;
            if (read != header.Length)
                ReadExactly(stream, header, read, header.Length - read);

            uint length = ((uint)header[0] << 24) | ((uint)header[1] << 16) | ((uint)header[2] << 8) | header[3];
            if (length == 0)
                throw new InvalidDataException("收到空的协议帧。");
            if (length > (uint)maxBytes)
                throw new InvalidDataException("协议帧长度 " + length + " 超过上限 " + maxBytes + "。");

            byte[] body = new byte[(int)length];
            ReadExactly(stream, body, 0, body.Length);
            return StrictUtf8.GetString(body, 0, body.Length);
        }

        public static void WriteFrame(Stream stream, string json)
        {
            WriteFrame(stream, json, MaxFrameBytes);
        }

        public static void WriteFrame(Stream stream, string json, int maxBytes)
        {
            if (stream == null) throw new ArgumentNullException("stream");
            if (json == null) throw new ArgumentNullException("json");
            if (maxBytes < 1) throw new ArgumentOutOfRangeException("maxBytes");

            byte[] body = StrictUtf8.GetBytes(json);
            if (body.Length > maxBytes)
                throw new InvalidDataException("协议帧长度 " + body.Length + " 超过上限 " + maxBytes + "。");
            if (body.Length == 0)
                throw new InvalidDataException("协议帧不能为空。");

            uint length = (uint)body.Length;
            byte[] header = new byte[4]
            {
                (byte)(length >> 24),
                (byte)(length >> 16),
                (byte)(length >> 8),
                (byte)length,
            };
            stream.Write(header, 0, header.Length);
            stream.Write(body, 0, body.Length);
            stream.Flush();
        }

        private static int ReadSome(Stream stream, byte[] buffer, int offset, int count)
        {
            int total = 0;
            while (total < count)
            {
                int n = stream.Read(buffer, offset + total, count - total);
                if (n <= 0)
                    break;
                total += n;
            }
            return total;
        }

        private static void ReadExactly(Stream stream, byte[] buffer, int offset, int count)
        {
            int total = 0;
            while (total < count)
            {
                int n = stream.Read(buffer, offset + total, count - total);
                if (n <= 0)
                    throw new EndOfStreamException("协议帧在收满之前意外结束。");
                total += n;
            }
        }
    }
}
