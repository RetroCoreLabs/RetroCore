//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Buses.NDBus.Telnet
{
    public class CircularBuffer
    {
        private readonly byte[] buffer;
        private readonly int capacity;
        private int head;
        private int tail;
        private int count;

        public CircularBuffer(int capacity)
        {
            this.capacity = capacity;
            this.buffer = new byte[capacity];
            this.head = 0;
            this.tail = 0;
            this.count = 0;
        }

        public int AvailableToRead => count;
        public int AvailableToWrite => capacity - count;

        public void Write(byte b)
        {
            if (count >= capacity)
                throw new InvalidOperationException("Buffer overflow");

            buffer[tail] = b;
            tail = (tail + 1) % capacity;
            count++;
        }

        public void Write(byte[] data)
        {
            Write(data, 0, data.Length);
        }

        public void Write(ReadOnlySpan<byte> data)
        {
            if (data.Length > AvailableToWrite)
                throw new InvalidOperationException("Buffer overflow");

            foreach (byte b in data)
            {
                buffer[tail] = b;
                tail = (tail + 1) % capacity;
                count++;
            }
        }

        public void Write(byte[] data, int offset, int length)
        {
            if (length > AvailableToWrite)
                throw new InvalidOperationException("Buffer overflow");

            for (int i = 0; i < length; i++)
            {
                buffer[tail] = data[offset + i];
                tail = (tail + 1) % capacity;
                count++;
            }
        }

        public int Read(byte[] destination, int offset, int maxLength)
        {
            int bytesToRead = Math.Min(maxLength, count);

            for (int i = 0; i < bytesToRead; i++)
            {
                destination[offset + i] = buffer[head];
                head = (head + 1) % capacity;
                count--;
            }

            return bytesToRead;
        }

        public void WriteToFront(byte[] data, int offset, int length)
        {
            if (length > AvailableToWrite)
                throw new InvalidOperationException("Buffer overflow");

            // Move head backwards to make room
            head = (head - length + capacity) % capacity;
            count += length;

            // Write data starting from the new head position
            for (int i = 0; i < length; i++)
            {
                buffer[(head + i) % capacity] = data[offset + i];
            }
        }

        public void Clear()
        {
            head = tail = count = 0;
        }
    }
}
