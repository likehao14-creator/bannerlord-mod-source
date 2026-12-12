namespace RTSMouseOrders
{
    internal sealed class WheelGesture
    {
        internal bool IsPending { get; private set; }

        internal bool Step(bool pressed, bool down, bool released, bool eligible)
        {
            // Use the scene's release event so clicking over another UI layer stays native.
            bool open = eligible && released && (IsPending || pressed);
            IsPending = eligible && down && !released && (IsPending || pressed);
            return open;
        }

        internal void Cancel() => IsPending = false;
    }
}
