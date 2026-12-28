using System;

namespace Penchant.Core
{
    /// <summary>
    /// Smooths hard when the pen is nearly still and barely at all when it moves fast, which removes shake without adding lag.
    /// Casiez, Roussel and Vogel, "1 Euro Filter", CHI 2012.
    /// </summary>
    public class OneEuroFilter
    {
        double value, speed;
        bool started;

        public void Reset() { started = false; }

        /// <param name="react">How soon it notices the pen speeding up, in Hz.</param>
        public double Next(double x, double dt, double minCutoff, double beta, double react = 1)
        {
            if (!started) { started = true; value = x; speed = 0; return x; }
            speed += Alpha(react, dt) * ((x - value) / dt - speed);
            value += Alpha(minCutoff + beta * Math.Abs(speed), dt) * (x - value);
            return value;
        }

        static double Alpha(double cutoff, double dt) { return 1.0 / (1.0 + 1.0 / (2 * Math.PI * cutoff * dt)); }
    }
}
