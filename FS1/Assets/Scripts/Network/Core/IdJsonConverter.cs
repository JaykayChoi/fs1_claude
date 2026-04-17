using System;
using Newtonsoft.Json;

namespace FS1.Network.Core
{
    /// <summary>
    /// Handles JSON deserialization of auto-generated ID structs (AccountId, UserId, etc.)
    /// which wrap numeric primitives. The server sends these as JSON strings.
    /// </summary>
    public class IdJsonConverter : JsonConverter
    {
        public override bool CanConvert(Type objectType)
        {
            if (!objectType.IsValueType)
            {
                return false;
            }

            var valueProp = objectType.GetProperty("Value");
            if (valueProp == null)
            {
                return false;
            }
            var t = valueProp.PropertyType;
            return t == typeof(int) || t == typeof(uint) || t == typeof(ulong) || t == typeof(long);
        }

        public override object ReadJson(
            JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
        {
            System.Reflection.PropertyInfo valueProp = objectType.GetProperty("Value");
            Type valueType = valueProp.PropertyType;
            object numeric;

            if (reader.TokenType == JsonToken.String)
            {
                string s = (string)reader.Value;
                if (valueType == typeof(int)) numeric = int.Parse(s);
                else if (valueType == typeof(uint)) numeric = uint.Parse(s);
                else if (valueType == typeof(ulong)) numeric = ulong.Parse(s);
                else numeric = long.Parse(s);
            }
            else if (reader.TokenType == JsonToken.Integer)
            {
                numeric = Convert.ChangeType(reader.Value, valueType);
            }
            else
            {
                numeric = valueType == typeof(int) ? (object)0
                        : valueType == typeof(uint) ? (object)0u
                        : valueType == typeof(ulong) ? (object)0ul
                        : (object)0L;
            }

            System.Reflection.ConstructorInfo ctor = objectType.GetConstructor(new[] { valueType });
            return ctor.Invoke(new[] { numeric });
        }

        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
        {
            System.Reflection.PropertyInfo valueProp = value.GetType().GetProperty("Value");
            writer.WriteValue(valueProp.GetValue(value).ToString());
        }
    }
}
