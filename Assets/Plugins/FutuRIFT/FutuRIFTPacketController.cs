// Adapted from RTU-TVP/FutuRIFT-Plugin-Unity (a77cdc66680af1c5b405f1d759e1878ec3ab30c6). See LICENSE.md.
using System;

namespace FutuRIFT
{
    /// <summary>
    /// Класс <c>FutuRiftController</c> предназначен для управления устройством FutuRift через отправку UDP-сообщений.
    /// </summary>
    public class FutuRIFTController
    {
        private const byte ESC = 253;

        private readonly byte[] _buffer = new byte[33];
        private readonly ISender _sender;

        private float _pitch;
        private float _roll;

        /// <summary>
        /// Свойство для чтения и записи значения угла тангажа.
        /// Наклон вперед или назад.
        /// Значение ограничено в диапазоне от -15 до 21.
        /// </summary>
        public float Pitch
        {
            get => _pitch;
            set => _pitch = value.Clamp(-15, 21);
        }

        /// <summary>
        /// Свойство для чтения и записи значения угла крена.
        /// Наклон влево или вправо.
        /// Значение ограничено в диапазоне от -18 до 18.
        /// </summary>
        public float Roll
        {
            get => _roll;
            set => _roll = value.Clamp(-18, 18);
        }

        /// <summary>
        /// Конструктор класса <c>FutuRiftController</c>.
        /// </summary>
        /// <param name="ip">IP-адрес по которому будет отправляться UDP-сообщение.</param>
        /// <param name="port">Порт по которому будет отправляться UDP-сообщение.</param>
        public FutuRIFTController(ISender sender)
        {
            _sender = sender;

            _buffer[0] = byte.MaxValue;
            _buffer[1] = 33;
            _buffer[2] = 12;
            _buffer[3] = 3;

        }

        // Send from Unity's update loop so a stalled game cannot keep sending an old pose.
        public void SendCurrentPose()
        {
            Array.Clear(_buffer, 4, _buffer.Length - 4);
            byte index = 4;

            Fill(ref index, _pitch);
            Fill(ref index, _roll);

            _buffer[index++] = 0;
            _buffer[index++] = 0;
            _buffer[index++] = 0;
            _buffer[index++] = 0;

            Fill(ref index, FullCRC(_buffer, 1, index));

            _buffer[index++] = 254;

            _sender.Send(_buffer);
        }

        private void Fill(ref byte index, float value)
        {
            var arr = BitConverter.GetBytes(value);
            foreach (var b in arr)
            {
                AddByte(ref index, b);
            }
        }

        private void Fill(ref byte index, ushort value)
        {
            var arr = BitConverter.GetBytes(value);
            foreach (var b in arr)
            {
                AddByte(ref index, b);
            }
        }

        private void AddByte(ref byte index, byte value)
        {
            if (value >= ESC)
            {
                _buffer[index++] = ESC;
                _buffer[index++] = (byte)(value - ESC);
            }
            else
            {
                _buffer[index++] = value;
            }
        }

        private static ushort FullCRC(byte[] p, int start, int end)
        {
            ushort crc = 58005;
            for (var i = start; i < end; i++)
            {
                if (p[i] == ESC)
                {
                    i++;
                    crc = CRC16(crc, (byte)(p[i] + ESC));
                }
                else
                {
                    crc = CRC16(crc, p[i]);
                }
            }

            return crc;
        }

        private static ushort CRC16(ushort crc, byte b)
        {
            var num1 = (ushort)(byte.MaxValue & (crc >> 8 ^ b));
            var num2 = (ushort)(num1 ^ (uint)num1 >> 4);
            return (ushort)((crc ^ num2 << 4 ^ num2 >> 3) << 8 ^ (num2 ^ num2 << 5) & byte.MaxValue);
        }
    }

    public interface ISender
    {
        void Send(byte[] data);
    }

    internal static class ComparableExtensions
    {
        /// <summary>
        /// Ограничивает значение в диапазоне от <paramref name="min"/> до <paramref name="max"/>.
        /// </summary>
        /// <param name="val">Значение для ограничения.</param>
        /// <param name="min">Минимальное значение.</param>
        /// <param name="max">Максимальное значение.</param>
        /// <typeparam name="T">Тип значения.</typeparam>
        /// <returns>Значение в диапазоне от <paramref name="min"/> до <paramref name="max"/>.</returns>
        public static T Clamp<T>(this T val, T min, T max) where T : IComparable<T>
        {
            return val.CompareTo(min) < 0 ? min : val.CompareTo(max) > 0 ? max : val;
        }
    }
}