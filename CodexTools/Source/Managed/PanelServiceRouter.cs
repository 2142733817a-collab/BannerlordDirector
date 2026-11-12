using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace BannerlordAnimationRender
{
    internal static class PanelServiceRouter
    {
        [DataContract]
        private sealed class Envelope
        {
            [DataMember(Name = "schema_version")] public int Version { get; set; }
        }

        // Routing reads JSON only. Each selected service is invoked once; engine
        // changes in protocol 2 are enqueued for the owning scene's editor tick.
        internal static string Handle(string request, string gameRoot)
        {
            if (string.IsNullOrWhiteSpace(request) || request.Length > PanelDataTransport.MaxRequestChars)
                return "{\"ok\":false,\"message\":\"请求为空或过长。\"}";
            string trimmed = request.Trim();
            if (!trimmed.StartsWith("{", StringComparison.Ordinal) || !trimmed.EndsWith("}", StringComparison.Ordinal))
                return "{\"ok\":false,\"message\":\"面板请求必须为 JSON 对象。\"}";
            try
            {
                Envelope envelope;
                using (var input = new MemoryStream(Encoding.UTF8.GetBytes(request), false))
                    envelope = (Envelope)new DataContractJsonSerializer(typeof(Envelope),
                        new DataContractJsonSerializerSettings { MaxItemsInObjectGraph = 65536 }).ReadObject(input);
                if (envelope == null) throw new SerializationException("Missing envelope.");
                if (envelope.Version == 2) return EditorDirectorService.Handle(request);
                if (envelope.Version == 0 || envelope.Version == 1)
                    return RenderPanelService.Handle(request, gameRoot);
                return "{\"ok\":false,\"message\":\"不支持该面板协议版本。\"}";
            }
            catch
            {
                return "{\"ok\":false,\"message\":\"面板请求无效。\"}";
            }
        }
    }
}
