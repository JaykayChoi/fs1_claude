using UnityEngine;

namespace FS1.Views.Ocean.Format
{
    public static class PortEtaFormatter
    {
        public static string Format(int? seconds)
        {
            if (seconds == null)
            {
                return "—";
            }

            int s = seconds.Value;
            if (s < 60)
            {
                return "1분";
            }

            if (s < 3600)
            {
                return $"{Mathf.RoundToInt(s / 60f)}분";
            }

            int hours = s / 3600;
            int mins = (s % 3600) / 60;
            return mins == 0 ? $"{hours}시간" : $"{hours}시간{mins}분";
        }
    }
}
