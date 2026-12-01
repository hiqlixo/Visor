namespace Visor.Recording;

/// <summary>Onde os quadros da gravação vão parar: um GIF (<see cref="GifWriter"/>) ou um MP4 (<see cref="Mp4Writer"/>).</summary>
internal interface IFrameWriter : IDisposable
{
    int Width { get; }

    int Height { get; }

    /// <summary>Bytes já gravados no arquivo (aproximado no MP4, que guarda parte na memória até o fim).</summary>
    long Bytes { get; }

    /// <summary>Um quadro BGRA de cima para baixo, Width × Height, no tempo dele desde o começo da gravação.</summary>
    void Add(ReadOnlySpan<byte> bgra, TimeSpan time);

    /// <summary>Conclui o arquivo; o último quadro fica na tela até <paramref name="end"/>.</summary>
    void Finish(TimeSpan end);
}
