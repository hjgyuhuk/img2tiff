# Goal
- Convert input images (PNG, JPG, JPEG) to high-quality black-and-white TIFF G4 format.
- Support both individual one-to-one conversion and merging multiple images into a single multi-page TIFF file.
- Provide advanced local adaptive thresholding (binarization) algorithms like Sauvola and Niblack to optimize document readability for OCR or archiving, alongside standard global thresholding.

# Constraints & Preferences
- Developed using .NET 8.0 as a cross-platform console application.
- Use `Spectre.Console` and `Spectre.Console.Cli` for a modern, rich CLI interface.
- Use `SkiaSharp` for fast cross-platform image decoding and manipulation.
- Use `BitMiracle.LibTiff.NET` for writing standard-compliant, compressed TIFF files (CCITT FAX4).
- Keep implementation clean, expressive, and performant (e.g., using integral images for local statistics).

# Progress

## Done
- Set up command line interface with arguments for files, output path, method selection, and threshold.
- Implemented image loading, grayscale conversion, and pixel-level binarization logic.
- Implemented efficient integral image data structures (`IntegralImage`) for computing local sum and sum of squares in $O(1)$ time complexity.
- Implemented four binarization methods:
  - **Global Threshold**: Basic quick thresholding.
  - **Niblack**: Local adaptive thresholding based on mean and standard deviation.
  - **Sauvola**: Advanced local adaptive thresholding particularly suited for stained or unevenly illuminated text documents.
  - **Hybrid**: Default method. Uses Sauvola as the full-page baseline and applies Niblack only within a small pixel-level refinement mask around Sauvola foreground components.
- Implemented high-performance CCITT FAX4 (G4) compressed TIFF encoding:
  - Single-page TIFF export (default).
  - Multi-page TIFF export (via `--output` option).

## In Progress
- None.

## Blocked
- None.

# Key Decisions
- **O(1) Local Adaptive Binarization**: Using an `IntegralImage` to perform local statistics calculations in $O(1)$ time per pixel. This ensures that Sauvola and Niblack with a typical 25x25 window run extremely fast regardless of the window size, making it suitable for high-resolution document scans.
- **Hybrid Masked Refinement**: The hybrid mode intentionally avoids merging component bounding boxes and applying Niblack across broad rectangles, because dense text can make that behave almost like full-page Niblack. Instead, it builds a dilated foreground pixel mask from Sauvola components and applies Niblack only inside that mask, preserving Sauvola's cleaner background handling.
- **TIFF G4 Encoding**: Leveraging `BitMiracle.LibTiff.Classic` with `Compression.CCITTFAX4` and `Photometric.MINISWHITE` field tags. This yields ultra-compact files for 1-bit black-and-white document images, adhering to standard TIFF archiving specifications.

# Lessons Learned

## ❌ Mistakes & Anti-patterns
- None so far.

## ✅ Viable Paths
- **Integral Image Strategy**: Using a helper class (`IntegralImage`) with pre-calculated cumulative sums and sum of squares makes local standard deviation math incredibly efficient compared to sliding-window loops.

# Next Steps
- Implement support for directory scanning and additional input formats if required.
- Add unit tests for `IntegralImage`, `Binarize` logic, and CLI command execution.
- Enhance CLI error handling for corrupted image files or access permissions.

# Critical Context
- The utility is geared towards high-performance document preprocessing, particularly useful before running Optical Character Recognition (OCR) systems or for archival of printed materials.

# Relevant Files and Their Purposes
- [Program.cs](file:///Volumes/KIOXIA/Code/PersonalProjects/img2tiff/img2tiff/Program.cs): Entry point containing the Spectre.Console command routing, adaptive binarization algorithms, integral image utility, and LibTiff-based file writing logic.
- [img2tiff.csproj](file:///Volumes/KIOXIA/Code/PersonalProjects/img2tiff/img2tiff/img2tiff.csproj): Project build file declaring .NET 8.0 target framework and NuGet package references (`BitMiracle.LibTiff.NET`, `SkiaSharp`, `Spectre.Console`).

# System Flow
```mermaid
flowchart TD
    A[CLI Input args] --> B{CommandApp: convert}
    B --> C[Validate Input Files]
    C --> D[Decode via SkiaSharp SKBitmap]
    D --> E[Convert to Grayscale ToGrayscale]
    E --> F{Binarization Method}
    F -->|global| G[GlobalBinarize]
    F -->|sauvola| H[IntegralImage -> SauvolaBinarize]
    F -->|niblack| I[IntegralImage -> NiblackBinarize]
    F -->|hybrid| N[IntegralImage -> Sauvola baseline -> Foreground mask -> Masked Niblack]
    G --> J{Merge Mode?}
    H --> J
    I --> J
    N --> J
    J -->|Yes| K[WriteMultiPageTiffG4]
    J -->|No| L[WriteTiffG4]
    K --> M[Output Multi-Page TIFF]
    L --> O[Output Single-Page TIFFs]
```
