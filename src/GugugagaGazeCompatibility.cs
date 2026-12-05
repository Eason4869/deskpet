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
        const string FaultyLegacyHalloweenPng="B7-B1-99-79-57-1C-9E-70-05-D0-2F-BA-F1-82-74-3B-2F-B7-13-E0-21-6A-7F-78-A6-E7-4F-20-77-BD-42-1E";

        internal static bool IsFaultyDefaultFrame(byte[] pixels)
        {
            return OfficialCompanionSnapshot.Digest(pixels)==FaultyDefaultFrame;
        }
        internal static bool IsFaultyHalloweenSheet(Stream stream,OutfitClipDefinition source)
        {
            if(source.Path!="halloween/gugugaga/gaze.png" || source.FrameCount!=16 || source.Columns!=4 || !stream.CanSeek)return false;
            long position=stream.Position;
            string expectedHash;
            switch(stream.Length-position) {
                case 3706050:expectedHash=FaultyHalloweenPng;break;
                case 4217417:expectedHash=FaultyLegacyHalloweenPng;break;
                default:return false;
            }
            try {using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(stream))==expectedHash;}
            finally {stream.Position=position;}
        }
    }
}
