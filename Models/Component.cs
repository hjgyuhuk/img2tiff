namespace img2tiff.Models;

public readonly record struct Component(int MinX, int MinY, int MaxX, int MaxY, int Area);
