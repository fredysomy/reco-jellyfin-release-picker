using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using RecoPlus.Engine;

namespace Jellyfin.Plugin.RecoPlus.ReleasePicker;

/// <summary>Radarr or Sonarr error with a readable, translatable message (never the API key).</summary>
public sealed class ArrException : Exception
{
    /// <summary>Error of a call to Radarr or Sonarr.</summary>
    /// <param name="packed">Packed message (<see cref="Texts.Pack"/>); <see cref="Exception.Message"/> is its English rendering (log).</param>
    /// <param name="status">HTTP code, if any.</param>
    public ArrException(string packed, HttpStatusCode? status = null)
        : base(Texts.Render(packed, "en"))
    {
        Packed = packed;
        Status = status;
    }

    /// <summary>Packed message, to render in the reader's language.</summary>
    public string Packed { get; }

    /// <summary>HTTP code, if any.</summary>
    public HttpStatusCode? Status { get; }

    /// <summary>Message of an error to show: packed for an Arr error, as is otherwise.</summary>
    public static string TextOf(Exception ex) => ex is ArrException a ? a.Packed : ex.Message;
}
