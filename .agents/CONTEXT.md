# Goal
- Convert input images (PNG, JPG, JPEG) to high-quality black-and-white TIFF G4 format.
- Support both individual one-to-one conversion and merging multiple images into a single multi-page TIFF file.
- Provide advanced local adaptive thresholding (binarization) algorithms like Sauvola, Niblack, Wolf-Jolion, and Su et al. to optimize document readability for OCR or archiving, alongside standard global thresholding.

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
- Implemented five binarization methods:
  - **Global Threshold**: Basic quick thresholding.
  - **Niblack**: Local adaptive thresholding based on mean and standard deviation.
  - **Sauvola**: Advanced local adaptive thresholding particularly suited for stained or unevenly illuminated text documents.
  - **Wolf-Jolion**: Enhanced local adaptive thresholding using global statistics (M = max σ, m = min pixel) for better adaptation to degraded documents and mixed content.
  - **Su et al.**: Contrast-based adaptive thresholding using local dynamic range (max-min) to construct contrast image, with adaptive threshold estimation.
- Refactored code structure: separated binarization algorithms into individual files under `Binarization/` directory with `IBinarizationAlgorithm` interface.
- Implemented high-performance CCITT FAX4 (G4) compressed TIFF encoding:
  - Single-page TIFF export (default).
  - Multi-page TIFF export (via `--output` option).

## In Progress
- None.

## Blocked
- None.

# Key Decisions
- **O(1) Local Adaptive Binarization**: Using an `IntegralImage` to perform local statistics calculations in $O(1)$ time per pixel. This ensures that Sauvola, Niblack, and Wolf-Jolion with a typical 25x25 window run extremely fast regardless of the window size, making it suitable for high-resolution document scans.
- **Wolf-Jolion Algorithm**: Implemented using the formula T(x,y) = μ(x,y) + k * (σ(x,y)/M - 1) * (μ(x,y) - m), where M is the maximum local standard deviation across the entire image, and m is the global minimum pixel value. This provides better adaptation to degraded documents compared to Sauvola's fixed R constant.
- **Su et al. Algorithm**: Uses local dynamic range (max-min) to construct contrast image C = (Imax - Imin) / (Imax + Imin + ε), then applies adaptive thresholding based on contrast level. High-contrast regions use T = Imin + α(Imax - Imin), low-contrast regions use T = (Imax + Imin) / 2.
- **Code Structure Refactoring**: Separated each binarization algorithm into its own file with a common `IBinarizationAlgorithm` interface, improving code organization and maintainability.
- **TIFF G4 Encoding**: Leveraging `BitMiracle.LibTiff.Classic` with `Compression.CCITTFAX4` and `Photometric.MINISWHITE` field tags. This yields ultra-compact files for 1-bit black-and-white document images, adhering to standard TIFF archiving specifications.

# Lessons Learned

## ❌ Mistakes & Anti-patterns
- None so far.

## ✅ Viable Paths
- **Integral Image Strategy**: Using a helper class (`IntegralImage`) with pre-calculated cumulative sums and sum of squares makes local standard deviation math incredibly efficient compared to sliding-window loops.
- **Interface-Based Algorithm Design**: Using `IBinarizationAlgorithm` interface allows easy addition of new binarization methods and clean separation of concerns.

# Next Steps
- Implement support for directory scanning and additional input formats if required.
- Add unit tests for `IntegralImage`, `Binarize` logic, and CLI command execution.
- Enhance CLI error handling for corrupted image files or access permissions.

# Critical Context
- The utility is geared towards high-performance document preprocessing, particularly useful before running Optical Character Recognition (OCR) systems or for archival of printed materials.

# Relevant Files and Their Purposes
- [Program.cs](file:///Volumes/KIOXIA/Code/PersonalProjects/img2tiff/img2tiff/Program.cs): Entry point containing the Spectre.Console command routing, TIFF writing logic, and algorithm selection.
- [img2tiff.csproj](file:///Volumes/KIOXIA/Code/PersonalProjects/img2tiff/img2tiff/img2tiff.csproj): Project build file declaring .NET 8.0 target framework and NuGet package references.
- [Binarization/IBinarizationAlgorithm.cs](file:///Volumes/KIOXIA/Code/PersonalProjects/img2tiff/img2tiff/Binarization/IBinarizationAlgorithm.cs): Common interface for all binarization algorithms.
- [Binarization/IntegralImage.cs](file:///Volumes/KIOXIA/Code/PersonalProjects/img2tiff/img2tiff/Binarization/IntegralImage.cs): Efficient integral image data structure for O(1) local statistics.
- [Binarization/GlobalBinarization.cs](file:///Volumes/KIOXIA/Code/PersonalProjects/img2tiff/img2tiff/Binarization/GlobalBinarization.cs): Global threshold binarization.
- [Binarization/NiblackBinarization.cs](file:///Volumes/KIOXIA/Code/PersonalProjects/img2tiff/img2tiff/Binarization/NiblackBinarization.cs): Niblack local adaptive thresholding.
- [Binarization/SauvolaBinarization.cs](file:///Volumes/KIOXIA/Code/PersonalProjects/img2tiff/img2tiff/Binarization/SauvolaBinarization.cs): Sauvola local adaptive thresholding.
- [Binarization/WolfJolionBinarization.cs](file:///Volumes/KIOXIA/Code/PersonalProjects/img2tiff/img2tiff/Binarization/WolfJolionBinarization.cs): Wolf-Jolion enhanced local adaptive thresholding.
- [Binarization/SuBinarization.cs](file:///Volumes/KIOXIA/Code/PersonalProjects/img2tiff/img2tiff/Binarization/SuBinarization.cs): Su et al. contrast-based adaptive thresholding.
- [Models/Component.cs](file:///Volumes/KIOXIA/Code/PersonalProjects/img2tiff/img2tiff/Models/Component.cs): Data structure for connected component analysis.
- [Helpers/BinarizationHelper.cs](file:///Volumes/KIOXIA/Code/PersonalProjects/img2tiff/img2tiff/Helpers/BinarizationHelper.cs): Shared helper methods for grayscale conversion, foreground detection, and mask operations.

# System Flow
```mermaid
flowchart TD
    A[CLI Input args] --> B{CommandApp: convert}
    B --> C[Validate Input Files]
    C --> D[Decode via SkiaSharp SKBitmap]
    D --> E[Convert to Grayscale]
    E --> F{Binarization Method}
    F -->|global| G[GlobalBinarization]
    F -->|niblack| H[NiblackBinarization]
    F -->|sauvola| I[SauvolaBinarization]
    F -->|wolf| W[WolfJolionBinarization]
    F -->|su| S[SuBinarization<br/>Contrast-based adaptive]
    G --> J{Merge Mode?}
    H --> J
    I --> J
    W --> J
    S --> J
    J -->|Yes| K[WriteMultiPageTiffG4]
    J -->|No| L[WriteTiffG4]
    K --> M[Output Multi-Page TIFF]
    L --> O[Output Single-Page TIFFs]
```
