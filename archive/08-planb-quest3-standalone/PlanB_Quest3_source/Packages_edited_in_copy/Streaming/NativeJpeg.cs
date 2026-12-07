#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using UnityEngine;

namespace Capstone.AutoDirector.Streaming
{
    /// <summary>
    /// JPEG encoding through Android's built-in libjpeg-turbo (android.graphics.Bitmap.compress) - much faster
    /// than the managed encoder, which matters for 1080p on the headset's mobile CPU.
    /// One instance per thread: call Attach() once on the worker thread first. Returns null on any failure so the
    /// caller can fall back to the managed JpegEncoder.
    /// </summary>
    public sealed class NativeJpeg
    {
        private readonly int _quality;
        private AndroidJavaObject _bitmap, _stream, _format;
        private AndroidJavaClass _byteBuffer;
        private int _w, _h;
        private byte[] _flip;
        private bool _failed;

        public NativeJpeg(int quality) { _quality = Mathf.Clamp(quality, 20, 95); }

        public static void Attach() { try { AndroidJNI.AttachCurrentThread(); } catch { } }
        public static void Detach() { try { AndroidJNI.DetachCurrentThread(); } catch { } }

        public byte[] Encode(byte[] rgba, int w, int h, bool flipY)
        {
            if (_failed) return null;
            try
            {
                if (_bitmap == null || _w != w || _h != h)
                {
                    if (_bitmap != null) { _bitmap.Call("recycle"); _bitmap.Dispose(); }
                    using (var bmpClass = new AndroidJavaClass("android.graphics.Bitmap"))
                    using (var cfgClass = new AndroidJavaClass("android.graphics.Bitmap$Config"))
                    using (var cfg = cfgClass.GetStatic<AndroidJavaObject>("ARGB_8888"))
                        _bitmap = bmpClass.CallStatic<AndroidJavaObject>("createBitmap", w, h, cfg);
                    _bitmap.Call("setHasAlpha", false);
                    if (_format == null)
                        using (var fmtClass = new AndroidJavaClass("android.graphics.Bitmap$CompressFormat"))
                            _format = fmtClass.GetStatic<AndroidJavaObject>("JPEG");
                    if (_stream == null) _stream = new AndroidJavaObject("java.io.ByteArrayOutputStream", 1 << 20);
                    if (_byteBuffer == null) _byteBuffer = new AndroidJavaClass("java.nio.ByteBuffer");
                    _w = w; _h = h;
                }

                byte[] src = rgba;
                if (flipY)
                {
                    int row = w * 4;
                    if (_flip == null || _flip.Length != row * h) _flip = new byte[row * h];
                    for (int y = 0; y < h; y++) Buffer.BlockCopy(rgba, (h - 1 - y) * row, _flip, y * row, row);
                    src = _flip;
                }

                using (var bb = _byteBuffer.CallStatic<AndroidJavaObject>("wrap", src))
                    _bitmap.Call("copyPixelsFromBuffer", bb);
                _stream.Call("reset");
                bool ok = _bitmap.Call<bool>("compress", _format, _quality, _stream);
                if (!ok) return null;
                return _stream.Call<byte[]>("toByteArray");
            }
            catch (Exception ex)
            {
                _failed = true;
                Debug.LogWarning("[AutoDirector] Native JPEG failed, using the managed encoder instead: " + ex.Message);
                return null;
            }
        }
    }
}
#endif
