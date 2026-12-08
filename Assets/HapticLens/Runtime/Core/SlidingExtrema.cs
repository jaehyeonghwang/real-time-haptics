using System.Collections.Generic;

namespace HapticLens
{
    /// <summary>Sliding-window maximum (or minimum) over time using a monotonic deque. O(1) amortised.</summary>
    public sealed class SlidingExtrema
    {
        readonly bool _isMax;
        readonly LinkedList<(double t, float v)> _deque = new LinkedList<(double t, float v)>();

        public SlidingExtrema(bool isMax) { _isMax = isMax; }

        public bool HasValue => _deque.Count > 0;
        public float Value => _deque.Count > 0 ? _deque.First.Value.v : 0f;

        public void Clear() => _deque.Clear();

        public float Push(double time, float value, double window)
        {
            while (_deque.Count > 0 && (_isMax ? _deque.Last.Value.v <= value : _deque.Last.Value.v >= value))
                _deque.RemoveLast();
            _deque.AddLast((time, value));
            while (_deque.Count > 1 && _deque.First.Value.t < time - window)
                _deque.RemoveFirst();
            return _deque.First.Value.v;
        }
    }
}
