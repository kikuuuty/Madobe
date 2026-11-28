using System;
using System.IO;
using System.Text;
using System.Collections.Generic;

namespace Madobe {
    // MessagePack values used by the Neovim RPC and ext_linegrid protocols.
    internal static class MsgPack {
        static int Byte(Stream s) {
            int n = s.ReadByte();
            if (n < 0) throw new EndOfStreamException();
            return n;
        }
        static ulong UInt(Stream s, int bytes) {
            ulong n = 0;
            while (bytes-- > 0) n = (n << 8) | (uint)Byte(s);
            return n;
        }
        static byte[] Bytes(Stream s, int size) {
            var data = new byte[size];
            for (int i = 0; i < size;) {
                int n = s.Read(data, i, size - i);
                if (n == 0) throw new EndOfStreamException();
                i += n;
            }
            return data;
        }
        static object[] ArrayValue(Stream s, int count) {
            var a = new object[count];
            for (int i = 0; i < count; i++) a[i] = Read(s);
            return a;
        }
        static object Map(Stream s, int count) {
            var map = new Dictionary<string,object>(count);
            for (int i = 0; i < count; i++) {
                string key = Convert.ToString(Read(s));
                map[key] = Read(s);
            }
            return map;
        }
        static string Str(Stream s, int n) { return Encoding.UTF8.GetString(Bytes(s,n)); }
        static object Ext(Stream s, int n) { Byte(s); return Bytes(s,n); }
        public static object Read(Stream s) {
            int t = Byte(s);
            if (t < 128) return t;
            if (t >= 224) return t - 256;
            if (t >= 160 && t <= 191) return Str(s,t & 31);
            if (t >= 144 && t <= 159) return ArrayValue(s,t & 15);
            if (t >= 128 && t <= 143) return Map(s,t & 15);
            switch (t) {
                case 192: return null;
                case 194: return false;
                case 195: return true;
                case 196: case 197: case 198: return Bytes(s,checked((int)UInt(s,1 << (t-196))));
                case 199: case 200: case 201: return Ext(s,checked((int)UInt(s,1 << (t-199))));
                case 202: case 203:
                    byte[] f = Bytes(s,t == 202 ? 4 : 8);
                    if (BitConverter.IsLittleEndian) Array.Reverse(f);
                    return t == 202 ? BitConverter.ToSingle(f,0) : BitConverter.ToDouble(f,0);
                case 204: case 205: case 206: case 207: return checked((long)UInt(s,1 << (t-204)));
                case 208: return (sbyte)Byte(s);
                case 209: return (short)UInt(s,2);
                case 210: return (int)UInt(s,4);
                case 211: return (long)UInt(s,8);
                case 212: case 213: case 214: case 215: case 216: return Ext(s,1 << (t-212));
                case 217: case 218: case 219: return Str(s,checked((int)UInt(s,1 << (t-217))));
                case 220: case 221: return ArrayValue(s,checked((int)UInt(s,t == 220 ? 2 : 4)));
                case 222: case 223: return Map(s,checked((int)UInt(s,t == 222 ? 2 : 4)));
                default: throw new InvalidDataException("Unknown MessagePack tag " + t);
            }
        }
        static void Number(Stream s, int tag, long value, int bytes) {
            s.WriteByte((byte)tag);
            for (int i = bytes-1; i >= 0; i--) s.WriteByte((byte)(value >> (8*i)));
        }
        static void Size(Stream s, int size, int fix, int limit, int shortTag, int longTag) {
            if (size < limit) s.WriteByte((byte)(fix | size));
            else if (size <= 65535) Number(s,shortTag,size,2);
            else Number(s,longTag,size,4);
        }
        public static void Write(Stream s, object v) {
            if (v == null) { s.WriteByte(192); return; }
            if (v is bool) { s.WriteByte((bool)v ? (byte)195 : (byte)194); return; }
            if (v is string) {
                byte[] b = Encoding.UTF8.GetBytes((string)v);
                Size(s,b.Length,160,32,218,219);
                s.Write(b,0,b.Length); return;
            }
            if (v is ArraySegment<byte>) {
                var bytes = (ArraySegment<byte>)v;
                Size(s,bytes.Count,160,32,218,219);
                s.Write(bytes.Array,bytes.Offset,bytes.Count); return;
            }
            var a = v as object[];
            if (a != null) {
                Size(s,a.Length,144,16,220,221);
                foreach (object item in a) Write(s,item);
                return;
            }
            var map = v as IDictionary<string,object>;
            if (map != null) {
                Size(s,map.Count,128,16,222,223);
                foreach (var kv in map) { Write(s,kv.Key); Write(s,kv.Value); }
                return;
            }
            long n = Convert.ToInt64(v);
            if (n >= -32 && n <= 127) s.WriteByte((byte)n);
            else if (n >= Int32.MinValue && n <= Int32.MaxValue) Number(s,210,n,4);
            else Number(s,211,n,8);
        }
    }
}
