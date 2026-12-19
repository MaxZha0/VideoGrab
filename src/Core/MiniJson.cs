using System;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace VideoGrab.Core
{
    /// <summary>极简 JSON 工具：使用 .NET Framework 自带的 JavaScriptSerializer，避免额外携带第三方 DLL。</summary>
    internal static class MiniJson
    {
        private static JavaScriptSerializer Create()
        {
            return new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 256 };
        }

        /// <summary>解析为 Dictionary&lt;string, object&gt; / object[] / 基础类型。</summary>
        public static object Parse(string json)
        {
            return Create().DeserializeObject(json);
        }

        public static string Serialize(object value)
        {
            return Create().Serialize(value);
        }

        public static T Deserialize<T>(string json)
        {
            return Create().Deserialize<T>(json);
        }

        public static IDictionary<string, object> AsObj(object v)
        {
            return v as IDictionary<string, object>;
        }

        public static object[] AsArr(object v)
        {
            return v as object[];
        }

        public static string AsStr(object v)
        {
            return v as string;
        }

        public static int AsInt(object v, int fallback)
        {
            if (v == null) return fallback;
            try { return Convert.ToInt32(v); }
            catch { return fallback; }
        }

        public static int? AsNullableInt(object v)
        {
            if (v == null) return null;
            try { return Convert.ToInt32(v); }
            catch { return null; }
        }

        public static object Get(IDictionary<string, object> o, string key)
        {
            object v;
            return o != null && o.TryGetValue(key, out v) ? v : null;
        }

        public static IDictionary<string, object> GetObj(IDictionary<string, object> o, string key)
        {
            return AsObj(Get(o, key));
        }

        public static object[] GetArr(IDictionary<string, object> o, string key)
        {
            return AsArr(Get(o, key));
        }

        public static string GetStr(IDictionary<string, object> o, string key)
        {
            return AsStr(Get(o, key));
        }
    }
}