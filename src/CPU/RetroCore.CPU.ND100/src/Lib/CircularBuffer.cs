//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RetroCore.CPU.ND100.Lib
{
    public class CircularBuffer<T>(int capacity)
    {
        private readonly T[] _buffer = new T[capacity];
        private int _head = capacity - 1;
        private int _tail;
        private int _size;

        public void Add(T item)
        {
            _head = (_head + 1) % _buffer.Length;
            _buffer[_head] = item;

            if (_size < _buffer.Length)
            {
                _size++;
            }
            else
            {
                _tail = (_tail + 1) % _buffer.Length; // Overwrite the oldest element
            }
        }

        public T[] ToArray()
        {
            var result = new T[_size];
            if (_size == 0) return result;

            if (_head >= _tail)
            {
                Array.Copy(_buffer, _tail, result, 0, _size);
            }
            else
            {
                Array.Copy(_buffer, _tail, result, 0, _buffer.Length - _tail);
                Array.Copy(_buffer, 0, result, _buffer.Length - _tail, _head + 1);
            }

            return result;
        }
    }
}
