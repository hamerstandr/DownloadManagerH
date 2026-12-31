using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DownloadManagerH.Models
{
    public static class DownloadSchedule
    {
        public static bool TryParseLocal(DateTime? date,string time,DateTime now,out DateTime result)
        {
            result=default;
            if(date is null||string.IsNullOrWhiteSpace(time))return false;
            var normalized=new string(time.Trim().Select(c=>char.GetUnicodeCategory(c)==UnicodeCategory.DecimalDigitNumber
                ? (char)('0'+(int)char.GetNumericValue(c)) : c).ToArray());
            if(!TimeSpan.TryParseExact(normalized,@"hh\:mm",CultureInfo.InvariantCulture,out var parsed)
                || parsed<TimeSpan.Zero||parsed>=TimeSpan.FromDays(1))return false;
            result=DateTime.SpecifyKind(date.Value.Date+parsed,DateTimeKind.Local);
            return result>now && !TimeZoneInfo.Local.IsInvalidTime(result);
        }
        public static bool IsDue(DownloadItem item,DateTime now)=>
            item.Status==DownloadStatus.Pending && item.ScheduledTime is DateTime time && time<=now;

        public static string GroupKey(string? group) => string.IsNullOrWhiteSpace(group) ? "پیش‌فرض" : group;

        // Existing presets are passive. The user must explicitly apply a future occurrence to a
        // snapshot of pending files; no legacy settings can start transfers on their own.
        public static bool TryNextGroupRun(string type, string time, DateTime? date,
            IEnumerable<string> weeklyDays, DateTime now, out DateTime result)
        {
            result=default;
            if(type=="تاریخ و زمان") return TryParseLocal(date,time,now,out result);
            if(type=="زمان")
            {
                return TryParseLocal(now.Date,time,now,out result) ||
                    TryParseLocal(now.Date.AddDays(1),time,now,out result);
            }
            if(type!="هفتگی") return false;
            var days=new HashSet<string>(weeklyDays);
            string[] dayCodes={"ی","د","س","چ","پ","ج","ش"};
            for(int offset=0;offset<=7;offset++)
            {
                var day=now.Date.AddDays(offset);
                if(days.Contains(dayCodes[(int)day.DayOfWeek]) && TryParseLocal(day,time,now,out result)) return true;
            }
            return false;
        }

        public static IReadOnlyList<DownloadItem> SelectDueItems(IEnumerable<DownloadItem> items,
            DateTime now, Func<DownloadItem,bool> isRunning, int availableGlobalSlots)
        {
            var snapshot=items.ToArray();
            var active=snapshot.Where(i=>i.ScheduledBatchId.HasValue && isRunning(i))
                .GroupBy(i=>i.ScheduledBatchId!.Value).ToDictionary(g=>g.Key,g=>g.Count());
            var selected=new List<DownloadItem>();
            foreach(var item in snapshot.Where(i=>IsDue(i,now) && !isRunning(i))
                .OrderBy(i=>i.ScheduledTime).ThenBy(i=>i.ScheduledBatchOrder))
            {
                if(selected.Count>=Math.Max(0,availableGlobalSlots)) break;
                if(item.ScheduledBatchId is Guid batch)
                {
                    active.TryGetValue(batch,out int count);
                    if(count>=Math.Clamp(item.ScheduledBatchConcurrency,1,32)) continue;
                    active[batch]=count+1;
                }
                selected.Add(item);
            }
            return selected;
        }
    }
}