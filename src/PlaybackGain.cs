using System;

namespace Dafeiyu
{
    internal static class PlaybackGain
    {
        internal const double Maximum=2;

        internal static double Linear(int volume)
        {
            double level=Math.Max(0,Math.Min(100,volume))/100.0;
            double upper=Math.Max(0,2*level-1);
            return level+(Maximum-1)*upper*upper;
        }

        internal static void AmplifyPcm16(byte[] bytes,int offset,int length,double multiplier)
        {
            if(multiplier<=1)return;
            int end=offset+length;
            for(int index=offset;index<end;index+=2)
            {
                short original=unchecked((short)(bytes[index]|bytes[index+1]<<8));
                int magnitude=Math.Abs((int)original);
                int ceiling=original<0?32768:32767;
                int knee=Math.Max(24576,magnitude);
                double boosted=magnitude*multiplier;
                if(boosted>knee)
                {
                    // Compress the extra gain near full scale without making loud samples quieter.
                    int headroom=ceiling-knee;
                    double excess=boosted-knee;
                    boosted=knee+headroom*excess/(headroom+excess);
                }
                int sample=(int)Math.Round(boosted)*(original<0?-1:1);
                bytes[index]=unchecked((byte)sample);
                bytes[index+1]=unchecked((byte)(sample>>8));
            }
        }
    }
}
