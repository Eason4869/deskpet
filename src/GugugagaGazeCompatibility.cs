using System;
using System.IO;
using System.Security.Cryptography;

namespace Dafeiyu
{
    internal static class GugugagaGazeCompatibility
    {
        // The released default and Halloween sheets paint sector 14 looking right.
        // Sector 13 is the adjacent upper-left pose that visibly turns left.
        internal const int UpperLeft=14;
        internal const int AdjacentUpperLeft=13;
        const string FaultyDefaultFrame="b20ac1bd65eb518ced033a5edf98bf628e1914b92480511955457a0fb0ab847f";
        const string FaultyHalloweenPng="AF-9E-43-5B-B9-F6-B6-DE-2E-EA-23-1B-D7-61-63-24-43-95-79-27-0C-0D-A8-81-FA-56-36-2A-20-DF-32-AA";

        internal static bool IsFaultyDefaultFrame(byte[] pixels)
        {
            return OfficialCompanionSnapshot.Digest(pixels)==FaultyDefaultFrame;
        }
        internal static bool IsFaultyHalloweenSheet(Stream stream,OutfitClipDefinition source)
        {
            if(source.Path!="halloween/gugugaga/gaze.png" || source.FrameCount!=16 || source.Columns!=4 || !stream.CanSeek)return false;
            long position=stream.Position;
            if(stream.Length-position!=3706050)return false;
            try {using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(stream))==FaultyHalloweenPng;}
            finally {stream.Position=position;}
        }
    }
}
