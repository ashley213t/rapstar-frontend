# Rapstar

A WinUI 3 rap generation app that uses a local language model to generate lyrics and a Python backend for beat generation and audio processing.

## Repository Structure

This repository contains the WinUI 3 frontend only.

| Component | Location |
|---|---|
| WinUI 3 frontend | This repo |
| Python backend source | Separate repo (link here) |
| Language model (`.gguf`) | Not in version control (see below) |

## Backend

The Python backend is compiled using Nuitka and run as a separate process by the frontend. The source code lives in a separate repository. The compiled backend binary should be placed at: Rapstar-WinUI/Backend/

## Language Model

The app requires a `.gguf` model file which is not included in this repository due to its size. Place the model file in: Rapstar-WinUI/models/

## Getting Started

1. Clone this repo
2. Place the compiled backend in `Rapstar-WinUI/Backend/`
3. Place the model file in `Rapstar-WinUI/models/`
4. Open `Rapstar-WinUI.sln` in Visual Studio and build