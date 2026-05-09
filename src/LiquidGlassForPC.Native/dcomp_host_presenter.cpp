#include <windows.h>
#include <d3d11.h>
#include <d3dcompiler.h>
#include <dxgi1_2.h>
#include <dcomp.h>
#include <inspectable.h>
#include <windows.graphics.directx.direct3d11.interop.h>
#include <wrl/client.h>

#include "dcomp_host_shaders.h"

#include <cstddef>
#include <cstring>
#include <new>

using Microsoft::WRL::ComPtr;

namespace {

struct __declspec(uuid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1")) IDirect3DDxgiInterfaceAccessLocal : public IUnknown {
  virtual HRESULT STDMETHODCALLTYPE GetInterface(REFIID iid, void** object) = 0;
};

constexpr UINT kTimingQueryCount = 5;
constexpr UINT kTimingSampleInterval = 30;
constexpr int kCompositionScale = 2;

enum BlurImplementation {
  BlurImplementationDual = 0,
  BlurImplementationBox = 1,
  BlurImplementationGaussian = 2,
  BlurImplementationThreeBox = 3,
};

struct TimingSnapshot {
  UINT size;
  UINT sequence;
  UINT valid;
  UINT usedSharedTexture;
  UINT cachedPresent;
  UINT materialWidth;
  UINT materialHeight;
  UINT halfWidth;
  UINT halfHeight;
  UINT quarterWidth;
  UINT quarterHeight;
  double gpuTotalMs;
  double gpuDownsampleHalfMs;
  double gpuDownsampleQuarterMs;
  double gpuUpsampleHalfMs;
  double gpuMaterialMs;
  double cpuTotalMs;
  double cpuInputCopyMs;
  double cpuSharedSyncMs;
  double cpuRenderMs;
  double cpuPresentMs;
};

struct Presenter {
  HWND hwnd = nullptr;
  int materialWidth = 0;
  int materialHeight = 0;
  int currentMaterialX = 0;
  int currentMaterialY = 0;
  int currentSourceX = 0;
  int currentSourceY = 0;
  int sourceWidth = 0;
  int sourceHeight = 0;
  int cropWidth = 0;
  int cropHeight = 0;
  int sharedCropWidth = 0;
  int sharedCropHeight = 0;
  int currentPanelX = 0;
  int currentPanelY = 0;
  int currentPanelWidth = 0;
  int currentPanelHeight = 0;
  int currentRadius = 0;
  ComPtr<ID3D11Device> d3dDevice;
  ComPtr<ID3D11DeviceContext> d3dContext;
  ComPtr<IDXGISwapChain1> swapChain;
  ComPtr<IDXGISwapChain1> visibleSwapChainHold;
  int heldVisibleMaterialX = 0;
  int heldVisibleMaterialY = 0;
  int heldVisiblePanelX = 0;
  int heldVisiblePanelY = 0;
  bool heldFrameCanFollowPanel = false;
  int visibleMaterialX = 0;
  int visibleMaterialY = 0;
  int visiblePanelX = 0;
  int visiblePanelY = 0;
  bool presentedFrameCanFollowPanel = false;
  ComPtr<ID3D11VertexShader> vertexShader;
  ComPtr<ID3D11PixelShader> copyPixelShader;
  ComPtr<ID3D11PixelShader> downsamplePixelShader;
  ComPtr<ID3D11PixelShader> upsamplePixelShader;
  ComPtr<ID3D11PixelShader> boxHorizontalPixelShader;
  ComPtr<ID3D11PixelShader> boxVerticalPixelShader;
  ComPtr<ID3D11PixelShader> gaussianHorizontalPixelShader;
  ComPtr<ID3D11PixelShader> gaussianVerticalPixelShader;
  ComPtr<ID3D11PixelShader> materialPixelShader;
  ComPtr<ID3D11SamplerState> samplerState;
  ComPtr<ID3D11RasterizerState> scissorRasterizerState;
  ComPtr<ID3D11Buffer> materialConstants;
  int downsampleHalfWidth = 0;
  int downsampleHalfHeight = 0;
  int downsampleQuarterWidth = 0;
  int downsampleQuarterHeight = 0;
  ComPtr<ID3D11Texture2D> downsampleHalfTexture;
  ComPtr<ID3D11RenderTargetView> downsampleHalfTarget;
  ComPtr<ID3D11ShaderResourceView> downsampleHalfView;
  ComPtr<ID3D11Texture2D> downsampleQuarterTexture;
  ComPtr<ID3D11RenderTargetView> downsampleQuarterTarget;
  ComPtr<ID3D11ShaderResourceView> downsampleQuarterView;
  ComPtr<ID3D11Texture2D> upsampleHalfTexture;
  ComPtr<ID3D11RenderTargetView> upsampleHalfTarget;
  ComPtr<ID3D11ShaderResourceView> upsampleHalfView;
  int blurFullWidth = 0;
  int blurFullHeight = 0;
  ComPtr<ID3D11Texture2D> blurTempATexture;
  ComPtr<ID3D11RenderTargetView> blurTempATarget;
  ComPtr<ID3D11ShaderResourceView> blurTempAView;
  ComPtr<ID3D11Texture2D> blurTempBTexture;
  ComPtr<ID3D11RenderTargetView> blurTempBTarget;
  ComPtr<ID3D11ShaderResourceView> blurTempBView;
  ComPtr<ID3D11RenderTargetView> backBufferTarget;
  int readbackCacheWidth = 0;
  int readbackCacheHeight = 0;
  ComPtr<ID3D11Texture2D> readbackCacheTexture;
  ComPtr<ID3D11Texture2D> cropTexture;
  ComPtr<ID3D11ShaderResourceView> cropView;
  ComPtr<ID3D11Texture2D> sourceCacheTexture;
  bool hasFullSourceCacheFrame = false;
  bool fullSourceCacheUsesSharedTexture = false;
  bool cachedMaterialFrameUsesFullSource = false;
  ComPtr<ID3D11Device> sharedSourceDevice;
  ComPtr<ID3D11DeviceContext> sharedSourceContext;
  ComPtr<ID3D11Texture2D> sharedSourceTexture;
  ComPtr<IDXGIKeyedMutex> sharedSourceMutex;
  ComPtr<ID3D11Texture2D> sharedPresenterTexture;
  ComPtr<IDXGIKeyedMutex> sharedPresenterMutex;
  ComPtr<ID3D11ShaderResourceView> sharedPresenterView;
  DXGI_FORMAT inputFormat = DXGI_FORMAT_UNKNOWN;
  bool hasCachedMaterialFrame = false;
  bool cachedMaterialUsesSharedTexture = false;
  int cachedBlurImplementation = BlurImplementationDual;
  UINT presentCounter = 0;
  UINT timingSequence = 0;
  TimingSnapshot lastTiming = {};
  ComPtr<ID3D11Query> timingDisjointQuery;
  ComPtr<ID3D11Query> timingQueries[kTimingQueryCount];
  ComPtr<IDCompositionDevice> dcompDevice;
  ComPtr<IDCompositionTarget> dcompTarget;
  ComPtr<IDCompositionVisual> rootVisual;
  ComPtr<IDCompositionVisual> materialVisual;
  ComPtr<IDCompositionScaleTransform> materialScaleTransform;
  bool pendingVisualSwitch = false;
};

struct MaterialConstants {
  float materialSize_panelOrigin[4];
  float panelSize_radius_mode[4];
  float blur_sat_exp_tint[4];
  float liquidParams[4];
  float sourceSize_targetSize[4];
  float sourceOrigin_sourceSize[4];
};

bool SameComIdentity(IUnknown* left, IUnknown* right);

double CpuNowMs() {
  LARGE_INTEGER frequency = {};
  LARGE_INTEGER counter = {};
  QueryPerformanceFrequency(&frequency);
  QueryPerformanceCounter(&counter);
  return static_cast<double>(counter.QuadPart) * 1000.0 / static_cast<double>(frequency.QuadPart);
}

int CompositionRenderWidth(int logicalWidth) {
  return logicalWidth * kCompositionScale;
}

int CompositionRenderHeight(int logicalHeight) {
  return logicalHeight * kCompositionScale;
}

int CompositionRenderWidth(Presenter* presenter) {
  return presenter ? CompositionRenderWidth(presenter->materialWidth) : 0;
}

int CompositionRenderHeight(Presenter* presenter) {
  return presenter ? CompositionRenderHeight(presenter->materialHeight) : 0;
}

HRESULT CompileCopyShader(const char* entryPoint, const char* target, ID3DBlob** shaderBlob) {
  ComPtr<ID3DBlob> errors;
  return D3DCompile(
    kCopyShader,
    strlen(kCopyShader),
    nullptr,
    nullptr,
    nullptr,
    entryPoint,
    target,
    0,
    0,
    shaderBlob,
    errors.ReleaseAndGetAddressOf());
}

HRESULT CreateCopyPixelShader(Presenter* presenter, const char* entryPoint, ComPtr<ID3D11PixelShader>& shader) {
  ComPtr<ID3DBlob> shaderBlob;
  HRESULT hr = CompileCopyShader(entryPoint, "ps_4_0", shaderBlob.GetAddressOf());
  if (FAILED(hr)) {
    return hr;
  }

  return presenter->d3dDevice->CreatePixelShader(
    shaderBlob->GetBufferPointer(),
    shaderBlob->GetBufferSize(),
    nullptr,
    shader.GetAddressOf());
}

HRESULT InitializeCopyShaders(Presenter* presenter) {
  if (!presenter || !presenter->d3dDevice) {
    return E_INVALIDARG;
  }

  ComPtr<ID3DBlob> vsBlob;
  HRESULT hr = CompileCopyShader("VSMain", "vs_4_0", vsBlob.GetAddressOf());
  if (FAILED(hr)) return hr;

  hr = presenter->d3dDevice->CreateVertexShader(
    vsBlob->GetBufferPointer(),
    vsBlob->GetBufferSize(),
    nullptr,
    presenter->vertexShader.GetAddressOf());
  if (FAILED(hr)) return hr;

  struct PixelShaderSpec {
    const char* entryPoint;
    ComPtr<ID3D11PixelShader>* output;
  };
  PixelShaderSpec pixelShaders[] = {
    {"PSCopy", &presenter->copyPixelShader},
    {"PSDownsample", &presenter->downsamplePixelShader},
    {"PSUpsample", &presenter->upsamplePixelShader},
    {"PSBoxBlurHorizontal", &presenter->boxHorizontalPixelShader},
    {"PSBoxBlurVertical", &presenter->boxVerticalPixelShader},
    {"PSGaussianHorizontal", &presenter->gaussianHorizontalPixelShader},
    {"PSGaussianVertical", &presenter->gaussianVerticalPixelShader},
    {"PSMain", &presenter->materialPixelShader},
  };

  for (const PixelShaderSpec& spec : pixelShaders) {
    hr = CreateCopyPixelShader(presenter, spec.entryPoint, *spec.output);
    if (FAILED(hr)) return hr;
  }

  D3D11_SAMPLER_DESC samplerDesc = {};
  samplerDesc.Filter = D3D11_FILTER_MIN_MAG_MIP_LINEAR;
  samplerDesc.AddressU = D3D11_TEXTURE_ADDRESS_CLAMP;
  samplerDesc.AddressV = D3D11_TEXTURE_ADDRESS_CLAMP;
  samplerDesc.AddressW = D3D11_TEXTURE_ADDRESS_CLAMP;
  samplerDesc.ComparisonFunc = D3D11_COMPARISON_NEVER;
  samplerDesc.MinLOD = 0;
  samplerDesc.MaxLOD = D3D11_FLOAT32_MAX;
  hr = presenter->d3dDevice->CreateSamplerState(&samplerDesc, presenter->samplerState.GetAddressOf());
  if (FAILED(hr)) return hr;

  D3D11_BUFFER_DESC constantDesc = {};
  constantDesc.ByteWidth = sizeof(MaterialConstants);
  constantDesc.Usage = D3D11_USAGE_DEFAULT;
  constantDesc.BindFlags = D3D11_BIND_CONSTANT_BUFFER;
  constantDesc.CPUAccessFlags = 0;
  constantDesc.MiscFlags = 0;
  return presenter->d3dDevice->CreateBuffer(&constantDesc, nullptr, presenter->materialConstants.GetAddressOf());
}

int Downsample2(int value) {
  return value <= 1 ? 1 : (value + 1) / 2;
}

int FilterWidth(Presenter* presenter) {
  return presenter && presenter->sourceWidth > 0 ? presenter->sourceWidth : (presenter ? presenter->materialWidth : 0);
}

int FilterHeight(Presenter* presenter) {
  return presenter && presenter->sourceHeight > 0 ? presenter->sourceHeight : (presenter ? presenter->materialHeight : 0);
}

D3D11_TEXTURE2D_DESC Texture2DDesc(
  int width,
  int height,
  DXGI_FORMAT format,
  UINT bindFlags,
  UINT miscFlags = 0) {
  D3D11_TEXTURE2D_DESC desc = {};
  desc.Width = static_cast<UINT>(width);
  desc.Height = static_cast<UINT>(height);
  desc.MipLevels = 1;
  desc.ArraySize = 1;
  desc.Format = format;
  desc.SampleDesc.Count = 1;
  desc.SampleDesc.Quality = 0;
  desc.Usage = D3D11_USAGE_DEFAULT;
  desc.BindFlags = bindFlags;
  desc.CPUAccessFlags = 0;
  desc.MiscFlags = miscFlags;
  return desc;
}

HRESULT CreateRenderTexture(
  Presenter* presenter,
  int width,
  int height,
  ComPtr<ID3D11Texture2D>& texture,
  ComPtr<ID3D11RenderTargetView>& target,
  ComPtr<ID3D11ShaderResourceView>& view) {
  if (!presenter || !presenter->d3dDevice || width <= 0 || height <= 0) {
    return E_INVALIDARG;
  }

  D3D11_TEXTURE2D_DESC textureDesc = Texture2DDesc(
    width,
    height,
    DXGI_FORMAT_B8G8R8A8_UNORM,
    D3D11_BIND_RENDER_TARGET | D3D11_BIND_SHADER_RESOURCE);
  HRESULT hr = presenter->d3dDevice->CreateTexture2D(&textureDesc, nullptr, texture.GetAddressOf());
  if (FAILED(hr)) return hr;
  hr = presenter->d3dDevice->CreateRenderTargetView(texture.Get(), nullptr, target.GetAddressOf());
  if (FAILED(hr)) return hr;
  return presenter->d3dDevice->CreateShaderResourceView(texture.Get(), nullptr, view.GetAddressOf());
}

HRESULT EnsureTimingQueries(Presenter* presenter) {
  if (!presenter || !presenter->d3dDevice) {
    return E_INVALIDARG;
  }

  if (presenter->timingDisjointQuery) {
    return S_OK;
  }

  D3D11_QUERY_DESC disjointDesc = {};
  disjointDesc.Query = D3D11_QUERY_TIMESTAMP_DISJOINT;
  HRESULT hr = presenter->d3dDevice->CreateQuery(&disjointDesc, presenter->timingDisjointQuery.GetAddressOf());
  if (FAILED(hr)) return hr;

  D3D11_QUERY_DESC timestampDesc = {};
  timestampDesc.Query = D3D11_QUERY_TIMESTAMP;
  for (UINT index = 0; index < kTimingQueryCount; ++index) {
    hr = presenter->d3dDevice->CreateQuery(&timestampDesc, presenter->timingQueries[index].GetAddressOf());
    if (FAILED(hr)) return hr;
  }

  return S_OK;
}

void ResetTimingQueries(Presenter* presenter) {
  if (!presenter) {
    return;
  }

  presenter->timingDisjointQuery.Reset();
  for (UINT index = 0; index < kTimingQueryCount; ++index) {
    presenter->timingQueries[index].Reset();
  }
}

void FillTimingDimensions(Presenter* presenter, TimingSnapshot* timing) {
  if (!presenter || !timing) {
    return;
  }

  timing->materialWidth = static_cast<UINT>(presenter->materialWidth);
  timing->materialHeight = static_cast<UINT>(presenter->materialHeight);
  timing->halfWidth = static_cast<UINT>(presenter->downsampleHalfWidth);
  timing->halfHeight = static_cast<UINT>(presenter->downsampleHalfHeight);
  timing->quarterWidth = static_cast<UINT>(presenter->downsampleQuarterWidth);
  timing->quarterHeight = static_cast<UINT>(presenter->downsampleQuarterHeight);
}

bool ShouldProfilePresent(Presenter* presenter) {
  if (!presenter) {
    return false;
  }

  ++presenter->presentCounter;
  return presenter->presentCounter == 1 || (presenter->presentCounter % kTimingSampleInterval) == 0;
}

HRESULT ResolveGpuTiming(Presenter* presenter, TimingSnapshot* timing) {
  if (!presenter || !timing || !presenter->d3dContext || !presenter->timingDisjointQuery) {
    return E_INVALIDARG;
  }

  D3D11_QUERY_DATA_TIMESTAMP_DISJOINT disjoint = {};
  while (presenter->d3dContext->GetData(presenter->timingDisjointQuery.Get(), &disjoint, sizeof(disjoint), 0) == S_FALSE) {
    Sleep(0);
  }

  UINT64 stamps[kTimingQueryCount] = {};
  for (UINT index = 0; index < kTimingQueryCount; ++index) {
    while (presenter->d3dContext->GetData(presenter->timingQueries[index].Get(), &stamps[index], sizeof(UINT64), 0) == S_FALSE) {
      Sleep(0);
    }
  }

  if (disjoint.Disjoint || disjoint.Frequency == 0) {
    timing->valid = 0;
    return S_FALSE;
  }

  const double toMs = 1000.0 / static_cast<double>(disjoint.Frequency);
  timing->gpuDownsampleHalfMs = static_cast<double>(stamps[1] - stamps[0]) * toMs;
  timing->gpuDownsampleQuarterMs = static_cast<double>(stamps[2] - stamps[1]) * toMs;
  timing->gpuUpsampleHalfMs = static_cast<double>(stamps[3] - stamps[2]) * toMs;
  timing->gpuMaterialMs = static_cast<double>(stamps[4] - stamps[3]) * toMs;
  timing->gpuTotalMs = static_cast<double>(stamps[4] - stamps[0]) * toMs;
  timing->valid = 1;
  return S_OK;
}

HRESULT EnsureMaterialTargets(Presenter* presenter) {
  if (!presenter || !presenter->d3dDevice || !presenter->swapChain) {
    return E_INVALIDARG;
  }

  HRESULT hr = S_OK;
  const int filterWidth = FilterWidth(presenter);
  const int filterHeight = FilterHeight(presenter);
  const int halfWidth = Downsample2(filterWidth);
  const int halfHeight = Downsample2(filterHeight);
  const int quarterWidth = Downsample2(halfWidth);
  const int quarterHeight = Downsample2(halfHeight);

  if (!presenter->downsampleHalfTexture ||
      !presenter->downsampleQuarterTexture ||
      !presenter->upsampleHalfTexture ||
      presenter->downsampleHalfWidth != halfWidth ||
      presenter->downsampleHalfHeight != halfHeight ||
      presenter->downsampleQuarterWidth != quarterWidth ||
      presenter->downsampleQuarterHeight != quarterHeight) {
    presenter->downsampleHalfView.Reset();
    presenter->downsampleHalfTarget.Reset();
    presenter->downsampleHalfTexture.Reset();
    presenter->downsampleQuarterView.Reset();
    presenter->downsampleQuarterTarget.Reset();
    presenter->downsampleQuarterTexture.Reset();
    presenter->upsampleHalfView.Reset();
    presenter->upsampleHalfTarget.Reset();
    presenter->upsampleHalfTexture.Reset();

    presenter->downsampleHalfWidth = halfWidth;
    presenter->downsampleHalfHeight = halfHeight;
    presenter->downsampleQuarterWidth = quarterWidth;
    presenter->downsampleQuarterHeight = quarterHeight;

    hr = CreateRenderTexture(
      presenter,
      halfWidth,
      halfHeight,
      presenter->downsampleHalfTexture,
      presenter->downsampleHalfTarget,
      presenter->downsampleHalfView);
    if (FAILED(hr)) return hr;

    hr = CreateRenderTexture(
      presenter,
      quarterWidth,
      quarterHeight,
      presenter->downsampleQuarterTexture,
      presenter->downsampleQuarterTarget,
      presenter->downsampleQuarterView);
    if (FAILED(hr)) return hr;

    hr = CreateRenderTexture(
      presenter,
      halfWidth,
      halfHeight,
      presenter->upsampleHalfTexture,
      presenter->upsampleHalfTarget,
      presenter->upsampleHalfView);
    if (FAILED(hr)) return hr;
  }

  if (!presenter->blurTempATexture ||
      !presenter->blurTempBTexture ||
      presenter->blurFullWidth != filterWidth ||
      presenter->blurFullHeight != filterHeight) {
    presenter->blurTempAView.Reset();
    presenter->blurTempATarget.Reset();
    presenter->blurTempATexture.Reset();
    presenter->blurTempBView.Reset();
    presenter->blurTempBTarget.Reset();
    presenter->blurTempBTexture.Reset();

    presenter->blurFullWidth = filterWidth;
    presenter->blurFullHeight = filterHeight;

    hr = CreateRenderTexture(
      presenter,
      filterWidth,
      filterHeight,
      presenter->blurTempATexture,
      presenter->blurTempATarget,
      presenter->blurTempAView);
    if (FAILED(hr)) return hr;

    hr = CreateRenderTexture(
      presenter,
      filterWidth,
      filterHeight,
      presenter->blurTempBTexture,
      presenter->blurTempBTarget,
      presenter->blurTempBView);
    if (FAILED(hr)) return hr;
  }

  if (!presenter->backBufferTarget) {
    ComPtr<ID3D11Texture2D> backBuffer;
    hr = presenter->swapChain->GetBuffer(
      0,
      __uuidof(ID3D11Texture2D),
      reinterpret_cast<void**>(backBuffer.GetAddressOf()));
    if (FAILED(hr)) return hr;

    hr = presenter->d3dDevice->CreateRenderTargetView(backBuffer.Get(), nullptr, presenter->backBufferTarget.GetAddressOf());
    if (FAILED(hr)) return hr;
  }

  return S_OK;
}

HRESULT EnsureReadbackCache(Presenter* presenter) {
  if (!presenter || !presenter->d3dDevice) {
    return E_INVALIDARG;
  }

  const int width = CompositionRenderWidth(presenter);
  const int height = CompositionRenderHeight(presenter);
  if (width <= 0 || height <= 0) {
    return E_INVALIDARG;
  }

  if (presenter->readbackCacheTexture &&
      presenter->readbackCacheWidth == width &&
      presenter->readbackCacheHeight == height) {
    return S_OK;
  }

  presenter->readbackCacheTexture.Reset();
  presenter->readbackCacheWidth = width;
  presenter->readbackCacheHeight = height;

  D3D11_TEXTURE2D_DESC desc = {};
  desc.Width = static_cast<UINT>(width);
  desc.Height = static_cast<UINT>(height);
  desc.MipLevels = 1;
  desc.ArraySize = 1;
  desc.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
  desc.SampleDesc.Count = 1;
  desc.SampleDesc.Quality = 0;
  desc.Usage = D3D11_USAGE_DEFAULT;
  desc.BindFlags = 0;
  desc.CPUAccessFlags = 0;
  desc.MiscFlags = 0;
  return presenter->d3dDevice->CreateTexture2D(&desc, nullptr, presenter->readbackCacheTexture.GetAddressOf());
}

HRESULT CaptureBackBufferForReadback(Presenter* presenter) {
  if (!presenter || !presenter->swapChain || !presenter->d3dContext) {
    return E_INVALIDARG;
  }

  HRESULT hr = EnsureReadbackCache(presenter);
  if (FAILED(hr)) return hr;

  ComPtr<ID3D11Texture2D> backBuffer;
  hr = presenter->swapChain->GetBuffer(
    0,
    __uuidof(ID3D11Texture2D),
    reinterpret_cast<void**>(backBuffer.GetAddressOf()));
  if (FAILED(hr)) return hr;

  presenter->d3dContext->CopyResource(presenter->readbackCacheTexture.Get(), backBuffer.Get());
  return S_OK;
}

HRESULT EnsureSameDeviceCrop(Presenter* presenter, DXGI_FORMAT sourceFormat) {
  if (!presenter || !presenter->d3dDevice) {
    return E_INVALIDARG;
  }

  const int width = FilterWidth(presenter);
  const int height = FilterHeight(presenter);
  if (presenter->cropTexture &&
      presenter->cropView &&
      presenter->inputFormat == sourceFormat &&
      presenter->cropWidth == width &&
      presenter->cropHeight == height) {
    return S_OK;
  }

  presenter->cropView.Reset();
  presenter->cropTexture.Reset();
  presenter->inputFormat = sourceFormat;
  presenter->cropWidth = width;
  presenter->cropHeight = height;

  D3D11_TEXTURE2D_DESC cropDesc = Texture2DDesc(width, height, sourceFormat, D3D11_BIND_SHADER_RESOURCE);

  HRESULT hr = presenter->d3dDevice->CreateTexture2D(&cropDesc, nullptr, presenter->cropTexture.GetAddressOf());
  if (FAILED(hr)) return hr;
  return presenter->d3dDevice->CreateShaderResourceView(presenter->cropTexture.Get(), nullptr, presenter->cropView.GetAddressOf());
}

void ResetSharedTextureBridge(Presenter* presenter) {
  if (!presenter) {
    return;
  }

  presenter->sharedPresenterView.Reset();
  presenter->sharedPresenterMutex.Reset();
  presenter->sharedPresenterTexture.Reset();
  presenter->sharedSourceMutex.Reset();
  presenter->sharedSourceTexture.Reset();
  presenter->sharedSourceContext.Reset();
  presenter->sharedSourceDevice.Reset();
}

HRESULT CreateSharedTextureBridge(Presenter* presenter, const D3D11_TEXTURE2D_DESC& desc, bool createPresenterView) {
  if (!presenter || !presenter->d3dDevice || !presenter->sharedSourceDevice) {
    return E_INVALIDARG;
  }

  HRESULT hr = presenter->sharedSourceDevice->CreateTexture2D(&desc, nullptr, presenter->sharedSourceTexture.GetAddressOf());
  if (FAILED(hr)) return hr;
  hr = presenter->sharedSourceTexture.As(&presenter->sharedSourceMutex);
  if (FAILED(hr)) return hr;

  ComPtr<IDXGIResource> sharedResource;
  hr = presenter->sharedSourceTexture.As(&sharedResource);
  if (FAILED(hr)) return hr;

  HANDLE sharedHandle = nullptr;
  hr = sharedResource->GetSharedHandle(&sharedHandle);
  if (FAILED(hr)) return hr;

  hr = presenter->d3dDevice->OpenSharedResource(
    sharedHandle,
    __uuidof(ID3D11Texture2D),
    reinterpret_cast<void**>(presenter->sharedPresenterTexture.GetAddressOf()));
  if (FAILED(hr)) return hr;

  hr = presenter->sharedPresenterTexture.As(&presenter->sharedPresenterMutex);
  if (FAILED(hr)) return hr;

  if (!createPresenterView) {
    return S_OK;
  }

  return presenter->d3dDevice->CreateShaderResourceView(presenter->sharedPresenterTexture.Get(), nullptr, presenter->sharedPresenterView.GetAddressOf());
}

HRESULT EnsureSharedCrop(Presenter* presenter, ID3D11Device* sourceDevice, DXGI_FORMAT sourceFormat) {
  if (!presenter || !presenter->d3dDevice || !sourceDevice) {
    return E_INVALIDARG;
  }

  if (presenter->sharedSourceTexture &&
      presenter->sharedSourceMutex &&
      presenter->sharedPresenterTexture &&
      presenter->sharedPresenterMutex &&
      presenter->sharedPresenterView &&
      presenter->sharedSourceDevice &&
      presenter->inputFormat == sourceFormat &&
      presenter->sharedCropWidth == FilterWidth(presenter) &&
      presenter->sharedCropHeight == FilterHeight(presenter) &&
      SameComIdentity(presenter->sharedSourceDevice.Get(), sourceDevice)) {
    return S_OK;
  }

  ResetSharedTextureBridge(presenter);
  presenter->inputFormat = sourceFormat;
  presenter->sharedCropWidth = FilterWidth(presenter);
  presenter->sharedCropHeight = FilterHeight(presenter);

  presenter->sharedSourceDevice = sourceDevice;
  sourceDevice->GetImmediateContext(presenter->sharedSourceContext.GetAddressOf());
  if (!presenter->sharedSourceContext) return E_FAIL;

  D3D11_TEXTURE2D_DESC sharedDesc = Texture2DDesc(
    presenter->sharedCropWidth,
    presenter->sharedCropHeight,
    sourceFormat,
    D3D11_BIND_SHADER_RESOURCE,
    D3D11_RESOURCE_MISC_SHARED_KEYEDMUTEX);

  return CreateSharedTextureBridge(presenter, sharedDesc, true);
}

void ResetSourceCacheResources(Presenter* presenter) {
  if (!presenter) {
    return;
  }

  presenter->sourceCacheTexture.Reset();
  ResetSharedTextureBridge(presenter);
  presenter->hasFullSourceCacheFrame = false;
  presenter->fullSourceCacheUsesSharedTexture = false;
  presenter->cachedMaterialFrameUsesFullSource = false;
  presenter->cachedBlurImplementation = BlurImplementationDual;
}

HRESULT EnsureSameDeviceSourceCache(Presenter* presenter, DXGI_FORMAT sourceFormat) {
  if (!presenter || !presenter->d3dDevice || presenter->sourceWidth <= 0 || presenter->sourceHeight <= 0) {
    return E_INVALIDARG;
  }

  if (presenter->sourceCacheTexture && presenter->inputFormat == sourceFormat) {
    return S_OK;
  }

  presenter->sourceCacheTexture.Reset();
  presenter->inputFormat = sourceFormat;

  D3D11_TEXTURE2D_DESC cacheDesc = Texture2DDesc(presenter->sourceWidth, presenter->sourceHeight, sourceFormat, 0);

  return presenter->d3dDevice->CreateTexture2D(&cacheDesc, nullptr, presenter->sourceCacheTexture.GetAddressOf());
}

HRESULT EnsureSharedSourceCache(Presenter* presenter, ID3D11Device* sourceDevice, DXGI_FORMAT sourceFormat) {
  if (!presenter || !presenter->d3dDevice || !sourceDevice || presenter->sourceWidth <= 0 || presenter->sourceHeight <= 0) {
    return E_INVALIDARG;
  }

  if (presenter->sharedSourceTexture &&
      presenter->sharedSourceMutex &&
      presenter->sharedPresenterTexture &&
      presenter->sharedPresenterMutex &&
      presenter->sharedSourceDevice &&
      presenter->inputFormat == sourceFormat &&
      SameComIdentity(presenter->sharedSourceDevice.Get(), sourceDevice)) {
    return S_OK;
  }

  ResetSharedTextureBridge(presenter);
  presenter->inputFormat = sourceFormat;

  presenter->sharedSourceDevice = sourceDevice;
  sourceDevice->GetImmediateContext(presenter->sharedSourceContext.GetAddressOf());
  if (!presenter->sharedSourceContext) return E_FAIL;

  D3D11_TEXTURE2D_DESC sharedDesc = Texture2DDesc(
    presenter->sourceWidth,
    presenter->sourceHeight,
    sourceFormat,
    0,
    D3D11_RESOURCE_MISC_SHARED_KEYEDMUTEX);

  return CreateSharedTextureBridge(presenter, sharedDesc, false);
}

HRESULT CopyCurrentMaterialFromFullSourceCache(Presenter* presenter, DXGI_FORMAT sourceFormat) {
  if (!presenter || presenter->materialWidth <= 0 || presenter->materialHeight <= 0) {
    return E_INVALIDARG;
  }

  HRESULT hr = EnsureSameDeviceCrop(presenter, sourceFormat);
  if (FAILED(hr)) return hr;

  const int localX = presenter->currentMaterialX - presenter->currentSourceX;
  const int localY = presenter->currentMaterialY - presenter->currentSourceY;
  if (localX < 0 || localY < 0 ||
      localX + presenter->materialWidth > presenter->sourceWidth ||
      localY + presenter->materialHeight > presenter->sourceHeight) {
    return E_BOUNDS;
  }

  ID3D11Texture2D* sourceTexture =
    presenter->fullSourceCacheUsesSharedTexture
      ? presenter->sharedPresenterTexture.Get()
      : presenter->sourceCacheTexture.Get();
  if (!sourceTexture) {
    return S_FALSE;
  }

  D3D11_BOX sourceBox = {};
  sourceBox.left = static_cast<UINT>(localX);
  sourceBox.top = static_cast<UINT>(localY);
  sourceBox.front = 0;
  sourceBox.right = static_cast<UINT>(localX + presenter->materialWidth);
  sourceBox.bottom = static_cast<UINT>(localY + presenter->materialHeight);
  sourceBox.back = 1;

  presenter->d3dContext->CopySubresourceRegion(
    presenter->cropTexture.Get(),
    0,
    0,
    0,
    0,
    sourceTexture,
    0,
    &sourceBox);
  return S_OK;
}

void SetPassSourceAndTarget(
  MaterialConstants* constants,
  float sourceWidth,
  float sourceHeight,
  float targetWidth,
  float targetHeight) {
  constants->sourceSize_targetSize[0] = sourceWidth;
  constants->sourceSize_targetSize[1] = sourceHeight;
  constants->sourceSize_targetSize[2] = targetWidth;
  constants->sourceSize_targetSize[3] = targetHeight;
}

HRESULT DrawFullscreenPass(
  Presenter* presenter,
  ID3D11RenderTargetView* target,
  int targetWidth,
  int targetHeight,
  ID3D11ShaderResourceView* sourceView,
  ID3D11PixelShader* pixelShader,
  const MaterialConstants& constants,
  const D3D11_RECT* scissorRect = nullptr) {
  if (!presenter || !target || targetWidth <= 0 || targetHeight <= 0 || !sourceView || !pixelShader) {
    return E_INVALIDARG;
  }

  D3D11_VIEWPORT viewport = {};
  viewport.TopLeftX = 0.0f;
  viewport.TopLeftY = 0.0f;
  viewport.Width = static_cast<float>(targetWidth);
  viewport.Height = static_cast<float>(targetHeight);
  viewport.MinDepth = 0.0f;
  viewport.MaxDepth = 1.0f;

  presenter->d3dContext->UpdateSubresource(presenter->materialConstants.Get(), 0, nullptr, &constants, 0, 0);

  ID3D11RenderTargetView* targets[] = { target };
  presenter->d3dContext->OMSetRenderTargets(1, targets, nullptr);
  presenter->d3dContext->RSSetViewports(1, &viewport);
  if (scissorRect) {
    if (!presenter->scissorRasterizerState) {
      return E_FAIL;
    }
    presenter->d3dContext->RSSetState(presenter->scissorRasterizerState.Get());
    presenter->d3dContext->RSSetScissorRects(1, scissorRect);
  } else {
    presenter->d3dContext->RSSetState(nullptr);
  }
  presenter->d3dContext->IASetInputLayout(nullptr);
  presenter->d3dContext->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
  presenter->d3dContext->VSSetShader(presenter->vertexShader.Get(), nullptr, 0);
  presenter->d3dContext->PSSetShader(pixelShader, nullptr, 0);

  ID3D11Buffer* constantBuffers[] = { presenter->materialConstants.Get() };
  presenter->d3dContext->PSSetConstantBuffers(0, 1, constantBuffers);

  ID3D11SamplerState* samplers[] = { presenter->samplerState.Get() };
  presenter->d3dContext->PSSetSamplers(0, 1, samplers);

  ID3D11ShaderResourceView* resources[] = { sourceView };
  presenter->d3dContext->PSSetShaderResources(0, 1, resources);
  presenter->d3dContext->Draw(3, 0);

  ID3D11ShaderResourceView* nullResources[] = { nullptr };
  presenter->d3dContext->PSSetShaderResources(0, 1, nullResources);
  if (scissorRect) {
    presenter->d3dContext->RSSetState(nullptr);
  }
  return S_OK;
}

bool BuildCurrentPanelScissorRect(Presenter* presenter, int margin, D3D11_RECT* outRect) {
  if (!presenter || !outRect || presenter->materialWidth <= 0 || presenter->materialHeight <= 0) {
    return false;
  }

  LONG left = static_cast<LONG>(presenter->currentPanelX - presenter->currentMaterialX - margin);
  LONG top = static_cast<LONG>(presenter->currentPanelY - presenter->currentMaterialY - margin);
  LONG right = static_cast<LONG>(presenter->currentPanelX - presenter->currentMaterialX + presenter->currentPanelWidth + margin);
  LONG bottom = static_cast<LONG>(presenter->currentPanelY - presenter->currentMaterialY + presenter->currentPanelHeight + margin);

  if (left < 0) left = 0;
  if (top < 0) top = 0;
  if (right > presenter->materialWidth) right = presenter->materialWidth;
  if (bottom > presenter->materialHeight) bottom = presenter->materialHeight;
  if (left >= right || top >= bottom) {
    return false;
  }

  outRect->left = left * kCompositionScale;
  outRect->top = top * kCompositionScale;
  outRect->right = right * kCompositionScale;
  outRect->bottom = bottom * kCompositionScale;
  return true;
}

int CachedFinalScissorMargin(float refractionAmount) {
  int margin = 4;
  if (refractionAmount > 0.0f) {
    margin = static_cast<int>(refractionAmount + 0.999f) + 4;
  }
  return margin;
}

MaterialConstants BuildMaterialConstants(
  Presenter* presenter,
  int mode,
  float blurRadius,
  float saturation,
  float exposure,
  float tintAlpha,
  float refractionHeight,
  float refractionAmount,
  float depthEffect,
  float contrast) {
  MaterialConstants constants = {};
  constants.materialSize_panelOrigin[0] = static_cast<float>(presenter->materialWidth);
  constants.materialSize_panelOrigin[1] = static_cast<float>(presenter->materialHeight);
  constants.materialSize_panelOrigin[2] = static_cast<float>(presenter->currentPanelX - presenter->currentMaterialX);
  constants.materialSize_panelOrigin[3] = static_cast<float>(presenter->currentPanelY - presenter->currentMaterialY);
  constants.panelSize_radius_mode[0] = static_cast<float>(presenter->currentPanelWidth);
  constants.panelSize_radius_mode[1] = static_cast<float>(presenter->currentPanelHeight);
  constants.panelSize_radius_mode[2] = static_cast<float>(presenter->currentRadius);
  constants.panelSize_radius_mode[3] = static_cast<float>(mode);
  constants.blur_sat_exp_tint[0] = blurRadius;
  constants.blur_sat_exp_tint[1] = saturation;
  constants.blur_sat_exp_tint[2] = exposure;
  constants.blur_sat_exp_tint[3] = tintAlpha;
  constants.liquidParams[0] = refractionHeight;
  constants.liquidParams[1] = refractionAmount;
  constants.liquidParams[2] = depthEffect;
  constants.liquidParams[3] = contrast;
  constants.sourceOrigin_sourceSize[0] = static_cast<float>(presenter->currentSourceX - presenter->currentMaterialX);
  constants.sourceOrigin_sourceSize[1] = static_cast<float>(presenter->currentSourceY - presenter->currentMaterialY);
  constants.sourceOrigin_sourceSize[2] = static_cast<float>(FilterWidth(presenter));
  constants.sourceOrigin_sourceSize[3] = static_cast<float>(FilterHeight(presenter));
  return constants;
}

int NormalizeBlurImplementation(int blurImplementation) {
  if (blurImplementation == BlurImplementationDual ||
      blurImplementation == BlurImplementationBox ||
      blurImplementation == BlurImplementationGaussian ||
      blurImplementation == BlurImplementationThreeBox) {
    return blurImplementation;
  }

  return BlurImplementationThreeBox;
}

HRESULT RenderTextureToBackBuffer(
  Presenter* presenter,
  ID3D11ShaderResourceView* sourceView,
  int blurImplementation,
  int mode,
  float blurRadius,
  float saturation,
  float exposure,
  float tintAlpha,
  float refractionHeight,
  float refractionAmount,
  float depthEffect,
  float contrast,
  TimingSnapshot* timing) {
  if (!presenter ||
      !sourceView ||
      !presenter->vertexShader ||
      !presenter->downsamplePixelShader ||
      !presenter->upsamplePixelShader ||
      !presenter->boxHorizontalPixelShader ||
      !presenter->boxVerticalPixelShader ||
      !presenter->gaussianHorizontalPixelShader ||
      !presenter->gaussianVerticalPixelShader ||
      !presenter->materialPixelShader ||
      !presenter->samplerState ||
      !presenter->materialConstants) {
    return E_INVALIDARG;
  }

  HRESULT hr = EnsureMaterialTargets(presenter);
  if (FAILED(hr)) return hr;
  if (timing) {
    hr = EnsureTimingQueries(presenter);
    if (FAILED(hr)) return hr;
    FillTimingDimensions(presenter, timing);
    presenter->d3dContext->Begin(presenter->timingDisjointQuery.Get());
    presenter->d3dContext->End(presenter->timingQueries[0].Get());
  }

  MaterialConstants constants = BuildMaterialConstants(
    presenter,
    mode,
    blurRadius,
    saturation,
    exposure,
    tintAlpha,
    refractionHeight,
    refractionAmount,
    depthEffect,
    contrast);
  const int activeBlurImplementation = NormalizeBlurImplementation(blurImplementation);
  const int compositionWidth = CompositionRenderWidth(presenter);
  const int compositionHeight = CompositionRenderHeight(presenter);

  if (blurRadius <= 0.001f) {
    float clear[4] = {0, 0, 0, 0};
    presenter->d3dContext->ClearRenderTargetView(presenter->backBufferTarget.Get(), clear);

    MaterialConstants passConstants = constants;
    SetPassSourceAndTarget(
      &passConstants,
      static_cast<float>(FilterWidth(presenter)),
      static_cast<float>(FilterHeight(presenter)),
      static_cast<float>(presenter->materialWidth),
      static_cast<float>(presenter->materialHeight));
    D3D11_RECT scissorRect = {};
    const bool hasScissorRect = BuildCurrentPanelScissorRect(presenter, CachedFinalScissorMargin(refractionAmount), &scissorRect);
    hr = DrawFullscreenPass(
      presenter,
      presenter->backBufferTarget.Get(),
      compositionWidth,
      compositionHeight,
      sourceView,
      presenter->materialPixelShader.Get(),
      passConstants,
      hasScissorRect ? &scissorRect : nullptr);
    if (FAILED(hr)) return hr;

    if (timing) {
      presenter->d3dContext->End(presenter->timingQueries[1].Get());
      presenter->d3dContext->End(presenter->timingQueries[2].Get());
      presenter->d3dContext->End(presenter->timingQueries[3].Get());
      presenter->d3dContext->End(presenter->timingQueries[4].Get());
      presenter->d3dContext->End(presenter->timingDisjointQuery.Get());
      HRESULT timingHr = ResolveGpuTiming(presenter, timing);
      if (FAILED(timingHr)) return timingHr;
    }
    return S_OK;
  }

  if (activeBlurImplementation == BlurImplementationBox ||
      activeBlurImplementation == BlurImplementationThreeBox ||
      activeBlurImplementation == BlurImplementationGaussian) {
    const int filterWidth = FilterWidth(presenter);
    const int filterHeight = FilterHeight(presenter);
    ID3D11PixelShader* horizontalShader =
      activeBlurImplementation == BlurImplementationBox ||
      activeBlurImplementation == BlurImplementationThreeBox
        ? presenter->boxHorizontalPixelShader.Get()
        : presenter->gaussianHorizontalPixelShader.Get();
    ID3D11PixelShader* verticalShader =
      activeBlurImplementation == BlurImplementationBox ||
      activeBlurImplementation == BlurImplementationThreeBox
        ? presenter->boxVerticalPixelShader.Get()
        : presenter->gaussianVerticalPixelShader.Get();

    MaterialConstants blurConstants = constants;
    SetPassSourceAndTarget(
      &blurConstants,
      static_cast<float>(filterWidth),
      static_cast<float>(filterHeight),
      static_cast<float>(filterWidth),
      static_cast<float>(filterHeight));

    int timingIndex = 1;
    auto endNextTiming = [&]() {
      if (timing && timingIndex <= 3) {
        presenter->d3dContext->End(presenter->timingQueries[timingIndex].Get());
        ++timingIndex;
      }
    };

    if (activeBlurImplementation == BlurImplementationThreeBox) {
      hr = DrawFullscreenPass(
        presenter,
        presenter->blurTempATarget.Get(),
        filterWidth,
        filterHeight,
        sourceView,
        horizontalShader,
        blurConstants);
      if (FAILED(hr)) return hr;
      hr = DrawFullscreenPass(
        presenter,
        presenter->blurTempBTarget.Get(),
        filterWidth,
        filterHeight,
        presenter->blurTempAView.Get(),
        verticalShader,
        blurConstants);
      if (FAILED(hr)) return hr;
      endNextTiming();

      hr = DrawFullscreenPass(
        presenter,
        presenter->blurTempATarget.Get(),
        filterWidth,
        filterHeight,
        presenter->blurTempBView.Get(),
        horizontalShader,
        blurConstants);
      if (FAILED(hr)) return hr;
      hr = DrawFullscreenPass(
        presenter,
        presenter->blurTempBTarget.Get(),
        filterWidth,
        filterHeight,
        presenter->blurTempAView.Get(),
        verticalShader,
        blurConstants);
      if (FAILED(hr)) return hr;
      endNextTiming();

      hr = DrawFullscreenPass(
        presenter,
        presenter->blurTempATarget.Get(),
        filterWidth,
        filterHeight,
        presenter->blurTempBView.Get(),
        horizontalShader,
        blurConstants);
      if (FAILED(hr)) return hr;
      hr = DrawFullscreenPass(
        presenter,
        presenter->blurTempBTarget.Get(),
        filterWidth,
        filterHeight,
        presenter->blurTempAView.Get(),
        verticalShader,
        blurConstants);
      if (FAILED(hr)) return hr;
      endNextTiming();
    } else {
      hr = DrawFullscreenPass(
        presenter,
        presenter->blurTempATarget.Get(),
        filterWidth,
        filterHeight,
        sourceView,
        horizontalShader,
        blurConstants);
      if (FAILED(hr)) return hr;
      endNextTiming();

      hr = DrawFullscreenPass(
        presenter,
        presenter->blurTempBTarget.Get(),
        filterWidth,
        filterHeight,
        presenter->blurTempAView.Get(),
        verticalShader,
        blurConstants);
      if (FAILED(hr)) return hr;
      endNextTiming();
      endNextTiming();
    }

    while (timing && timingIndex <= 3) {
      presenter->d3dContext->End(presenter->timingQueries[timingIndex].Get());
      ++timingIndex;
    }

    float clear[4] = {0, 0, 0, 0};
    presenter->d3dContext->ClearRenderTargetView(presenter->backBufferTarget.Get(), clear);
    MaterialConstants finalConstants = constants;
    finalConstants.blur_sat_exp_tint[0] = 0.0f;
    SetPassSourceAndTarget(
      &finalConstants,
      static_cast<float>(filterWidth),
      static_cast<float>(filterHeight),
      static_cast<float>(presenter->materialWidth),
      static_cast<float>(presenter->materialHeight));
    D3D11_RECT scissorRect = {};
    const bool hasScissorRect = BuildCurrentPanelScissorRect(presenter, CachedFinalScissorMargin(refractionAmount), &scissorRect);
    hr = DrawFullscreenPass(
      presenter,
      presenter->backBufferTarget.Get(),
      compositionWidth,
      compositionHeight,
      presenter->blurTempBView.Get(),
      presenter->materialPixelShader.Get(),
      finalConstants,
      hasScissorRect ? &scissorRect : nullptr);
    if (FAILED(hr)) return hr;
    if (timing) {
      presenter->d3dContext->End(presenter->timingQueries[4].Get());
      presenter->d3dContext->End(presenter->timingDisjointQuery.Get());
      HRESULT timingHr = ResolveGpuTiming(presenter, timing);
      if (FAILED(timingHr)) return timingHr;
    }
    return S_OK;
  }

  MaterialConstants passConstants = constants;
  SetPassSourceAndTarget(
    &passConstants,
    static_cast<float>(FilterWidth(presenter)),
    static_cast<float>(FilterHeight(presenter)),
    static_cast<float>(presenter->downsampleHalfWidth),
    static_cast<float>(presenter->downsampleHalfHeight));
  hr = DrawFullscreenPass(
    presenter,
    presenter->downsampleHalfTarget.Get(),
    presenter->downsampleHalfWidth,
    presenter->downsampleHalfHeight,
    sourceView,
    presenter->downsamplePixelShader.Get(),
    passConstants);
  if (FAILED(hr)) return hr;
  if (timing) {
    presenter->d3dContext->End(presenter->timingQueries[1].Get());
  }

  passConstants = constants;
  SetPassSourceAndTarget(
    &passConstants,
    static_cast<float>(presenter->downsampleHalfWidth),
    static_cast<float>(presenter->downsampleHalfHeight),
    static_cast<float>(presenter->downsampleQuarterWidth),
    static_cast<float>(presenter->downsampleQuarterHeight));
  hr = DrawFullscreenPass(
    presenter,
    presenter->downsampleQuarterTarget.Get(),
    presenter->downsampleQuarterWidth,
    presenter->downsampleQuarterHeight,
    presenter->downsampleHalfView.Get(),
    presenter->downsamplePixelShader.Get(),
    passConstants);
  if (FAILED(hr)) return hr;
  if (timing) {
    presenter->d3dContext->End(presenter->timingQueries[2].Get());
  }

  passConstants = constants;
  SetPassSourceAndTarget(
    &passConstants,
    static_cast<float>(presenter->downsampleQuarterWidth),
    static_cast<float>(presenter->downsampleQuarterHeight),
    static_cast<float>(presenter->downsampleHalfWidth),
    static_cast<float>(presenter->downsampleHalfHeight));
  hr = DrawFullscreenPass(
    presenter,
    presenter->upsampleHalfTarget.Get(),
    presenter->downsampleHalfWidth,
    presenter->downsampleHalfHeight,
    presenter->downsampleQuarterView.Get(),
    presenter->upsamplePixelShader.Get(),
    passConstants);
  if (FAILED(hr)) return hr;
  if (timing) {
    presenter->d3dContext->End(presenter->timingQueries[3].Get());
  }

  float clear[4] = {0, 0, 0, 0};
  presenter->d3dContext->ClearRenderTargetView(presenter->backBufferTarget.Get(), clear);
  passConstants = constants;
  SetPassSourceAndTarget(
    &passConstants,
    static_cast<float>(presenter->downsampleHalfWidth),
    static_cast<float>(presenter->downsampleHalfHeight),
    static_cast<float>(presenter->materialWidth),
    static_cast<float>(presenter->materialHeight));
  D3D11_RECT scissorRect = {};
  const bool hasScissorRect = BuildCurrentPanelScissorRect(presenter, CachedFinalScissorMargin(refractionAmount), &scissorRect);
  hr = DrawFullscreenPass(
    presenter,
    presenter->backBufferTarget.Get(),
    compositionWidth,
    compositionHeight,
    presenter->upsampleHalfView.Get(),
    presenter->materialPixelShader.Get(),
    passConstants,
    hasScissorRect ? &scissorRect : nullptr);
  if (FAILED(hr)) return hr;
  if (timing) {
    presenter->d3dContext->End(presenter->timingQueries[4].Get());
    presenter->d3dContext->End(presenter->timingDisjointQuery.Get());
    HRESULT timingHr = ResolveGpuTiming(presenter, timing);
    if (FAILED(timingHr)) return timingHr;
  }
  return S_OK;
}

HRESULT RenderCachedFinalToBackBuffer(
  Presenter* presenter,
  int blurImplementation,
  int mode,
  float blurRadius,
  float saturation,
  float exposure,
  float tintAlpha,
  float refractionHeight,
  float refractionAmount,
  float depthEffect,
  float contrast,
  TimingSnapshot* timing) {
  if (!presenter ||
      !presenter->backBufferTarget ||
      !presenter->vertexShader ||
      !presenter->materialPixelShader ||
      !presenter->samplerState ||
      !presenter->materialConstants) {
    return E_INVALIDARG;
  }

  const int activeBlurImplementation = NormalizeBlurImplementation(blurImplementation);
  const bool rawSource = blurRadius <= 0.001f;
  const bool dualBlur = !rawSource && activeBlurImplementation == BlurImplementationDual;
  ID3D11ShaderResourceView* sourceView =
    rawSource
      ? (presenter->cachedMaterialUsesSharedTexture ? presenter->sharedPresenterView.Get() : presenter->cropView.Get())
      : dualBlur
      ? presenter->upsampleHalfView.Get()
      : presenter->blurTempBView.Get();
  if (!sourceView) {
    return S_FALSE;
  }

  HRESULT hr = S_OK;
  if (timing) {
    hr = EnsureTimingQueries(presenter);
    if (FAILED(hr)) return hr;
    FillTimingDimensions(presenter, timing);
    presenter->d3dContext->Begin(presenter->timingDisjointQuery.Get());
    presenter->d3dContext->End(presenter->timingQueries[0].Get());
    presenter->d3dContext->End(presenter->timingQueries[1].Get());
    presenter->d3dContext->End(presenter->timingQueries[2].Get());
    presenter->d3dContext->End(presenter->timingQueries[3].Get());
  }

  MaterialConstants constants = BuildMaterialConstants(
    presenter,
    mode,
    blurRadius,
    saturation,
    exposure,
    tintAlpha,
    refractionHeight,
    refractionAmount,
    depthEffect,
    contrast);
  const int compositionWidth = CompositionRenderWidth(presenter);
  const int compositionHeight = CompositionRenderHeight(presenter);
  if (!dualBlur) {
    constants.blur_sat_exp_tint[0] = 0.0f;
  }
  SetPassSourceAndTarget(
    &constants,
    dualBlur ? static_cast<float>(presenter->downsampleHalfWidth) : static_cast<float>(FilterWidth(presenter)),
    dualBlur ? static_cast<float>(presenter->downsampleHalfHeight) : static_cast<float>(FilterHeight(presenter)),
    static_cast<float>(presenter->materialWidth),
    static_cast<float>(presenter->materialHeight));

  float clear[4] = {0, 0, 0, 0};
  presenter->d3dContext->ClearRenderTargetView(presenter->backBufferTarget.Get(), clear);

  D3D11_RECT scissorRect = {};
  const int scissorMargin = CachedFinalScissorMargin(refractionAmount);
  const bool hasScissorRect = BuildCurrentPanelScissorRect(presenter, scissorMargin, &scissorRect);
  hr = DrawFullscreenPass(
    presenter,
    presenter->backBufferTarget.Get(),
    compositionWidth,
    compositionHeight,
    sourceView,
    presenter->materialPixelShader.Get(),
    constants,
    hasScissorRect ? &scissorRect : nullptr);
  if (FAILED(hr)) return hr;

  if (timing) {
    presenter->d3dContext->End(presenter->timingQueries[4].Get());
    presenter->d3dContext->End(presenter->timingDisjointQuery.Get());
    HRESULT timingHr = ResolveGpuTiming(presenter, timing);
    if (FAILED(timingHr)) return timingHr;
  }

  return S_OK;
}

HRESULT ApplyMaterialVisualScale(Presenter* presenter) {
  if (!presenter || !presenter->dcompDevice || !presenter->materialVisual) {
    return E_INVALIDARG;
  }

  if (!presenter->materialScaleTransform) {
    HRESULT hr = presenter->dcompDevice->CreateScaleTransform(presenter->materialScaleTransform.GetAddressOf());
    if (FAILED(hr)) return hr;
  }

  const float scale = 1.0f / static_cast<float>(kCompositionScale);
  HRESULT hr = presenter->materialScaleTransform->SetCenterX(0.0f);
  if (FAILED(hr)) return hr;
  hr = presenter->materialScaleTransform->SetCenterY(0.0f);
  if (FAILED(hr)) return hr;
  hr = presenter->materialScaleTransform->SetScaleX(scale);
  if (FAILED(hr)) return hr;
  hr = presenter->materialScaleTransform->SetScaleY(scale);
  if (FAILED(hr)) return hr;
  hr = presenter->materialVisual->SetTransform(presenter->materialScaleTransform.Get());
  if (FAILED(hr)) return hr;

  ComPtr<IDCompositionVisual2> visual2;
  if (SUCCEEDED(presenter->materialVisual.As(&visual2)) && visual2) {
    visual2->SetBitmapInterpolationMode(DCOMPOSITION_BITMAP_INTERPOLATION_MODE_LINEAR);
  }

  return S_OK;
}

HRESULT MarkPresentedLayout(Presenter* presenter, bool canFollowPanel) {
  if (!presenter || !presenter->materialVisual) {
    return E_INVALIDARG;
  }

  HRESULT hr = presenter->materialVisual->SetOffsetX(static_cast<float>(presenter->currentMaterialX));
  if (FAILED(hr)) return hr;
  hr = presenter->materialVisual->SetOffsetY(static_cast<float>(presenter->currentMaterialY));
  if (FAILED(hr)) return hr;

  presenter->visibleMaterialX = presenter->currentMaterialX;
  presenter->visibleMaterialY = presenter->currentMaterialY;
  presenter->visiblePanelX = presenter->currentPanelX;
  presenter->visiblePanelY = presenter->currentPanelY;
  presenter->presentedFrameCanFollowPanel = canFollowPanel;
  return S_OK;
}

HRESULT SetPanelLayout(Presenter* presenter, int materialX, int materialY, int panelX, int panelY, int width, int height, int radius, bool commit) {
  if (!presenter || width <= 0 || height <= 0 || radius < 0) {
    return E_INVALIDARG;
  }

  presenter->currentMaterialX = materialX;
  presenter->currentMaterialY = materialY;
  presenter->currentPanelX = panelX;
  presenter->currentPanelY = panelY;
  presenter->currentPanelWidth = width;
  presenter->currentPanelHeight = height;
  presenter->currentRadius = radius;

  if (presenter->pendingVisualSwitch) {
    const int heldOffsetX = presenter->heldFrameCanFollowPanel
      ? presenter->heldVisibleMaterialX + panelX - presenter->heldVisiblePanelX
      : materialX;
    const int heldOffsetY = presenter->heldFrameCanFollowPanel
      ? presenter->heldVisibleMaterialY + panelY - presenter->heldVisiblePanelY
      : materialY;
    HRESULT hr = presenter->materialVisual->SetOffsetX(static_cast<float>(heldOffsetX));
    if (FAILED(hr)) return hr;
    hr = presenter->materialVisual->SetOffsetY(static_cast<float>(heldOffsetY));
    if (FAILED(hr)) return hr;
    return commit ? presenter->dcompDevice->Commit() : S_OK;
  }

  const int visualOffsetX = presenter->presentedFrameCanFollowPanel
    ? presenter->visibleMaterialX + panelX - presenter->visiblePanelX
    : materialX;
  const int visualOffsetY = presenter->presentedFrameCanFollowPanel
    ? presenter->visibleMaterialY + panelY - presenter->visiblePanelY
    : materialY;
  HRESULT hr = presenter->materialVisual->SetOffsetX(static_cast<float>(visualOffsetX));
  if (FAILED(hr)) return hr;
  hr = presenter->materialVisual->SetOffsetY(static_cast<float>(visualOffsetY));
  if (FAILED(hr)) return hr;

  return commit ? presenter->dcompDevice->Commit() : S_OK;
}

bool SameComIdentity(IUnknown* left, IUnknown* right) {
  if (!left || !right) {
    return false;
  }

  ComPtr<IUnknown> leftIdentity;
  ComPtr<IUnknown> rightIdentity;
  HRESULT hr = left->QueryInterface(__uuidof(IUnknown), reinterpret_cast<void**>(leftIdentity.GetAddressOf()));
  if (FAILED(hr)) return false;
  hr = right->QueryInterface(__uuidof(IUnknown), reinterpret_cast<void**>(rightIdentity.GetAddressOf()));
  if (FAILED(hr)) return false;
  return leftIdentity.Get() == rightIdentity.Get();
}

HRESULT CreateCompositionSwapChain(Presenter* presenter, int width, int height, IDXGISwapChain1** outSwapChain) {
  if (!presenter || !presenter->d3dDevice || width <= 0 || height <= 0 || !outSwapChain) {
    return E_INVALIDARG;
  }

  *outSwapChain = nullptr;

  ComPtr<IDXGIDevice> dxgiDevice;
  HRESULT hr = presenter->d3dDevice.As(&dxgiDevice);
  if (FAILED(hr)) return hr;

  ComPtr<IDXGIAdapter> dxgiAdapter;
  hr = dxgiDevice->GetAdapter(dxgiAdapter.GetAddressOf());
  if (FAILED(hr)) return hr;

  ComPtr<IDXGIFactory2> dxgiFactory;
  hr = dxgiAdapter->GetParent(__uuidof(IDXGIFactory2), reinterpret_cast<void**>(dxgiFactory.GetAddressOf()));
  if (FAILED(hr)) return hr;

  DXGI_SWAP_CHAIN_DESC1 swapDesc = {};
  swapDesc.Width = static_cast<UINT>(CompositionRenderWidth(width));
  swapDesc.Height = static_cast<UINT>(CompositionRenderHeight(height));
  swapDesc.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
  swapDesc.Stereo = FALSE;
  swapDesc.SampleDesc.Count = 1;
  swapDesc.SampleDesc.Quality = 0;
  swapDesc.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
  swapDesc.BufferCount = 2;
  swapDesc.Scaling = DXGI_SCALING_STRETCH;
  swapDesc.SwapEffect = DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL;
  swapDesc.AlphaMode = DXGI_ALPHA_MODE_PREMULTIPLIED;

  return dxgiFactory->CreateSwapChainForComposition(
    presenter->d3dDevice.Get(),
    &swapDesc,
    nullptr,
    outSwapChain);
}

HRESULT ClearSwapChainTransparent(Presenter* presenter, IDXGISwapChain1* swapChain) {
  if (!presenter || !presenter->d3dDevice || !presenter->d3dContext || !swapChain) {
    return E_INVALIDARG;
  }

  ComPtr<ID3D11Texture2D> backBuffer;
  HRESULT hr = swapChain->GetBuffer(
    0,
    __uuidof(ID3D11Texture2D),
    reinterpret_cast<void**>(backBuffer.GetAddressOf()));
  if (FAILED(hr)) return hr;

  ComPtr<ID3D11RenderTargetView> target;
  hr = presenter->d3dDevice->CreateRenderTargetView(backBuffer.Get(), nullptr, target.GetAddressOf());
  if (FAILED(hr)) return hr;

  float clear[4] = {0, 0, 0, 0};
  presenter->d3dContext->ClearRenderTargetView(target.Get(), clear);
  return swapChain->Present(0, 0);
}

HRESULT InitializeSwapChainFromVisibleFrame(
  Presenter* presenter,
  IDXGISwapChain1* swapChain,
  int materialX,
  int materialY) {
  if (!presenter || !presenter->d3dDevice || !presenter->d3dContext || !swapChain) {
    return E_INVALIDARG;
  }

  ComPtr<ID3D11Texture2D> nextBackBuffer;
  HRESULT hr = swapChain->GetBuffer(
    0,
    __uuidof(ID3D11Texture2D),
    reinterpret_cast<void**>(nextBackBuffer.GetAddressOf()));
  if (FAILED(hr)) return hr;

  ComPtr<ID3D11RenderTargetView> nextTarget;
  hr = presenter->d3dDevice->CreateRenderTargetView(nextBackBuffer.Get(), nullptr, nextTarget.GetAddressOf());
  if (FAILED(hr)) return hr;

  ID3D11RenderTargetView* nullTargets[] = { nullptr };
  presenter->d3dContext->OMSetRenderTargets(1, nullTargets, nullptr);

  float clear[4] = {0, 0, 0, 0};
  presenter->d3dContext->ClearRenderTargetView(nextTarget.Get(), clear);

  const bool hasHeldVisibleSwapChain = presenter->visibleSwapChainHold.Get() != nullptr;
  IDXGISwapChain1* sourceSwapChain = presenter->pendingVisualSwitch && hasHeldVisibleSwapChain
    ? presenter->visibleSwapChainHold.Get()
    : presenter->swapChain.Get();
  if (!sourceSwapChain) {
    return swapChain->Present(0, 0);
  }

  ComPtr<ID3D11Texture2D> sourceBackBuffer;
  hr = sourceSwapChain->GetBuffer(
    0,
    __uuidof(ID3D11Texture2D),
    reinterpret_cast<void**>(sourceBackBuffer.GetAddressOf()));
  if (FAILED(hr)) {
    return swapChain->Present(0, 0);
  }

  D3D11_TEXTURE2D_DESC sourceDesc = {};
  D3D11_TEXTURE2D_DESC nextDesc = {};
  sourceBackBuffer->GetDesc(&sourceDesc);
  nextBackBuffer->GetDesc(&nextDesc);

  int sourceMaterialX = presenter->pendingVisualSwitch && hasHeldVisibleSwapChain
    ? presenter->heldVisibleMaterialX
    : presenter->visibleMaterialX;
  int sourceMaterialY = presenter->pendingVisualSwitch && hasHeldVisibleSwapChain
    ? presenter->heldVisibleMaterialY
    : presenter->visibleMaterialY;

  int destX = (sourceMaterialX - materialX) * kCompositionScale;
  int destY = (sourceMaterialY - materialY) * kCompositionScale;
  int sourceLeft = 0;
  int sourceTop = 0;
  int copyWidth = static_cast<int>(sourceDesc.Width);
  int copyHeight = static_cast<int>(sourceDesc.Height);

  if (destX < 0) {
    sourceLeft = -destX;
    copyWidth -= sourceLeft;
    destX = 0;
  }

  if (destY < 0) {
    sourceTop = -destY;
    copyHeight -= sourceTop;
    destY = 0;
  }

  if (destX + copyWidth > static_cast<int>(nextDesc.Width)) {
    copyWidth = static_cast<int>(nextDesc.Width) - destX;
  }

  if (destY + copyHeight > static_cast<int>(nextDesc.Height)) {
    copyHeight = static_cast<int>(nextDesc.Height) - destY;
  }

  if (copyWidth > 0 && copyHeight > 0) {
    D3D11_BOX sourceBox = {};
    sourceBox.left = static_cast<UINT>(sourceLeft);
    sourceBox.top = static_cast<UINT>(sourceTop);
    sourceBox.front = 0;
    sourceBox.right = static_cast<UINT>(sourceLeft + copyWidth);
    sourceBox.bottom = static_cast<UINT>(sourceTop + copyHeight);
    sourceBox.back = 1;

    presenter->d3dContext->CopySubresourceRegion(
      nextBackBuffer.Get(),
      0,
      static_cast<UINT>(destX),
      static_cast<UINT>(destY),
      0,
      sourceBackBuffer.Get(),
      0,
      &sourceBox);
  }

  return swapChain->Present(0, 0);
}

void ResetSizeDependentResources(Presenter* presenter) {
  if (!presenter) {
    return;
  }

  if (presenter->d3dContext) {
    ID3D11RenderTargetView* nullTargets[] = { nullptr };
    presenter->d3dContext->OMSetRenderTargets(1, nullTargets, nullptr);
    ID3D11ShaderResourceView* nullResources[] = { nullptr };
    presenter->d3dContext->PSSetShaderResources(0, 1, nullResources);
    presenter->d3dContext->RSSetState(nullptr);
  }

  ResetTimingQueries(presenter);
  presenter->downsampleHalfView.Reset();
  presenter->downsampleHalfTarget.Reset();
  presenter->downsampleHalfTexture.Reset();
  presenter->downsampleQuarterView.Reset();
  presenter->downsampleQuarterTarget.Reset();
  presenter->downsampleQuarterTexture.Reset();
  presenter->upsampleHalfView.Reset();
  presenter->upsampleHalfTarget.Reset();
  presenter->upsampleHalfTexture.Reset();
  presenter->blurTempAView.Reset();
  presenter->blurTempATarget.Reset();
  presenter->blurTempATexture.Reset();
  presenter->blurTempBView.Reset();
  presenter->blurTempBTarget.Reset();
  presenter->blurTempBTexture.Reset();
  presenter->downsampleHalfWidth = 0;
  presenter->downsampleHalfHeight = 0;
  presenter->downsampleQuarterWidth = 0;
  presenter->downsampleQuarterHeight = 0;
  presenter->blurFullWidth = 0;
  presenter->blurFullHeight = 0;
  presenter->backBufferTarget.Reset();
  presenter->readbackCacheTexture.Reset();
  presenter->readbackCacheWidth = 0;
  presenter->readbackCacheHeight = 0;
  presenter->cropView.Reset();
  presenter->cropTexture.Reset();
  presenter->cropWidth = 0;
  presenter->cropHeight = 0;
  presenter->sourceCacheTexture.Reset();
  presenter->sharedPresenterView.Reset();
  presenter->sharedPresenterMutex.Reset();
  presenter->sharedPresenterTexture.Reset();
  presenter->sharedSourceMutex.Reset();
  presenter->sharedSourceTexture.Reset();
  presenter->sharedSourceContext.Reset();
  presenter->sharedSourceDevice.Reset();
  presenter->sharedCropWidth = 0;
  presenter->sharedCropHeight = 0;
  presenter->inputFormat = DXGI_FORMAT_UNKNOWN;
  presenter->hasCachedMaterialFrame = false;
  presenter->cachedMaterialUsesSharedTexture = false;
  presenter->hasFullSourceCacheFrame = false;
  presenter->fullSourceCacheUsesSharedTexture = false;
  presenter->cachedMaterialFrameUsesFullSource = false;
  presenter->cachedBlurImplementation = BlurImplementationDual;
}

HRESULT SetMaterialAndSourceRectDeferred(
  Presenter* presenter,
  int materialX,
  int materialY,
  int materialWidth,
  int materialHeight,
  int sourceX,
  int sourceY,
  int sourceWidth,
  int sourceHeight,
  int panelX,
  int panelY,
  int panelWidth,
  int panelHeight,
  int radius) {
  if (!presenter ||
      materialWidth <= 0 ||
      materialHeight <= 0 ||
      sourceWidth <= 0 ||
      sourceHeight <= 0 ||
      panelWidth <= 0 ||
      panelHeight <= 0 ||
      radius < 0) {
    return E_INVALIDARG;
  }

  const bool sizeChanged = materialWidth != presenter->materialWidth || materialHeight != presenter->materialHeight;
  const bool sourceChanged =
    sourceX != presenter->currentSourceX ||
    sourceY != presenter->currentSourceY ||
    sourceWidth != presenter->sourceWidth ||
    sourceHeight != presenter->sourceHeight;

  if (!sizeChanged) {
    if (sourceChanged) {
      presenter->currentSourceX = sourceX;
      presenter->currentSourceY = sourceY;
      presenter->sourceWidth = sourceWidth;
      presenter->sourceHeight = sourceHeight;
      ResetSourceCacheResources(presenter);
      presenter->hasCachedMaterialFrame = false;
      presenter->cachedMaterialUsesSharedTexture = false;
    }
    return SetPanelLayout(presenter, materialX, materialY, panelX, panelY, panelWidth, panelHeight, radius, false);
  }

  ComPtr<IDXGISwapChain1> nextSwapChain;
  HRESULT hr = CreateCompositionSwapChain(presenter, materialWidth, materialHeight, nextSwapChain.GetAddressOf());
  if (FAILED(hr)) return hr;
  hr = InitializeSwapChainFromVisibleFrame(presenter, nextSwapChain.Get(), materialX, materialY);
  if (FAILED(hr)) return hr;

  if (!presenter->pendingVisualSwitch) {
    presenter->visibleSwapChainHold = presenter->swapChain;
    presenter->heldVisibleMaterialX = presenter->visibleMaterialX;
    presenter->heldVisibleMaterialY = presenter->visibleMaterialY;
    presenter->heldVisiblePanelX = presenter->visiblePanelX;
    presenter->heldVisiblePanelY = presenter->visiblePanelY;
    presenter->heldFrameCanFollowPanel = presenter->presentedFrameCanFollowPanel;
  }
  presenter->swapChain = nextSwapChain;
  presenter->materialWidth = materialWidth;
  presenter->materialHeight = materialHeight;
  presenter->currentSourceX = sourceX;
  presenter->currentSourceY = sourceY;
  presenter->sourceWidth = sourceWidth;
  presenter->sourceHeight = sourceHeight;
  ResetSizeDependentResources(presenter);

  presenter->currentMaterialX = materialX;
  presenter->currentMaterialY = materialY;
  presenter->currentPanelX = panelX;
  presenter->currentPanelY = panelY;
  presenter->currentPanelWidth = panelWidth;
  presenter->currentPanelHeight = panelHeight;
  presenter->currentRadius = radius;
  presenter->pendingVisualSwitch = true;
  return S_OK;
}

HRESULT SetMaterialRectDeferred(
  Presenter* presenter,
  int materialX,
  int materialY,
  int materialWidth,
  int materialHeight,
  int panelX,
  int panelY,
  int panelWidth,
  int panelHeight,
  int radius) {
  return SetMaterialAndSourceRectDeferred(
    presenter,
    materialX,
    materialY,
    materialWidth,
    materialHeight,
    materialX,
    materialY,
    materialWidth,
    materialHeight,
    panelX,
    panelY,
    panelWidth,
    panelHeight,
    radius);
}

void ResetDeviceResources(Presenter* presenter) {
  if (!presenter) {
    return;
  }

  presenter->pendingVisualSwitch = false;
  presenter->visibleSwapChainHold.Reset();
  presenter->presentedFrameCanFollowPanel = false;
  presenter->heldFrameCanFollowPanel = false;
  presenter->materialVisual.Reset();
  presenter->rootVisual.Reset();
  presenter->dcompTarget.Reset();
  presenter->dcompDevice.Reset();
  presenter->samplerState.Reset();
  presenter->scissorRasterizerState.Reset();
  presenter->materialConstants.Reset();
  ResetTimingQueries(presenter);
  presenter->downsampleHalfView.Reset();
  presenter->downsampleHalfTarget.Reset();
  presenter->downsampleHalfTexture.Reset();
  presenter->downsampleQuarterView.Reset();
  presenter->downsampleQuarterTarget.Reset();
  presenter->downsampleQuarterTexture.Reset();
  presenter->upsampleHalfView.Reset();
  presenter->upsampleHalfTarget.Reset();
  presenter->upsampleHalfTexture.Reset();
  presenter->blurTempAView.Reset();
  presenter->blurTempATarget.Reset();
  presenter->blurTempATexture.Reset();
  presenter->blurTempBView.Reset();
  presenter->blurTempBTarget.Reset();
  presenter->blurTempBTexture.Reset();
  presenter->downsampleHalfWidth = 0;
  presenter->downsampleHalfHeight = 0;
  presenter->downsampleQuarterWidth = 0;
  presenter->downsampleQuarterHeight = 0;
  presenter->blurFullWidth = 0;
  presenter->blurFullHeight = 0;
  presenter->backBufferTarget.Reset();
  presenter->cropView.Reset();
  presenter->cropTexture.Reset();
  presenter->cropWidth = 0;
  presenter->cropHeight = 0;
  presenter->sourceCacheTexture.Reset();
  presenter->sharedPresenterView.Reset();
  presenter->sharedPresenterMutex.Reset();
  presenter->sharedPresenterTexture.Reset();
  presenter->sharedSourceMutex.Reset();
  presenter->sharedSourceTexture.Reset();
  presenter->sharedSourceContext.Reset();
  presenter->sharedSourceDevice.Reset();
  presenter->sharedCropWidth = 0;
  presenter->sharedCropHeight = 0;
  presenter->inputFormat = DXGI_FORMAT_UNKNOWN;
  presenter->hasCachedMaterialFrame = false;
  presenter->cachedMaterialUsesSharedTexture = false;
  presenter->hasFullSourceCacheFrame = false;
  presenter->fullSourceCacheUsesSharedTexture = false;
  presenter->cachedMaterialFrameUsesFullSource = false;
  presenter->cachedBlurImplementation = BlurImplementationDual;
  presenter->presentCounter = 0;
  presenter->lastTiming = {};
  presenter->materialPixelShader.Reset();
  presenter->gaussianVerticalPixelShader.Reset();
  presenter->gaussianHorizontalPixelShader.Reset();
  presenter->boxVerticalPixelShader.Reset();
  presenter->boxHorizontalPixelShader.Reset();
  presenter->upsamplePixelShader.Reset();
  presenter->downsamplePixelShader.Reset();
  presenter->vertexShader.Reset();
  presenter->swapChain.Reset();
  presenter->d3dContext.Reset();
  presenter->d3dDevice.Reset();
}

HRESULT InitializeDeviceResources(Presenter* presenter, ID3D11Device* existingDevice) {
  if (!presenter || !presenter->hwnd || presenter->materialWidth <= 0 || presenter->materialHeight <= 0) {
    return E_INVALIDARG;
  }

  ResetDeviceResources(presenter);

  HRESULT hr = S_OK;
  if (existingDevice) {
    presenter->d3dDevice = existingDevice;
    presenter->d3dDevice->GetImmediateContext(presenter->d3dContext.GetAddressOf());
    if (!presenter->d3dContext) {
      return E_FAIL;
    }
  } else {
    UINT flags = D3D11_CREATE_DEVICE_BGRA_SUPPORT;
    D3D_FEATURE_LEVEL featureLevels[] = {
      D3D_FEATURE_LEVEL_11_1,
      D3D_FEATURE_LEVEL_11_0,
      D3D_FEATURE_LEVEL_10_1,
      D3D_FEATURE_LEVEL_10_0,
    };
    D3D_FEATURE_LEVEL featureLevel = D3D_FEATURE_LEVEL_11_0;

    hr = D3D11CreateDevice(
      nullptr,
      D3D_DRIVER_TYPE_HARDWARE,
      nullptr,
      flags,
      featureLevels,
      ARRAYSIZE(featureLevels),
      D3D11_SDK_VERSION,
      presenter->d3dDevice.GetAddressOf(),
      &featureLevel,
      presenter->d3dContext.GetAddressOf());
    if (FAILED(hr)) return hr;
  }

  hr = InitializeCopyShaders(presenter);
  if (FAILED(hr)) return hr;

  D3D11_RASTERIZER_DESC scissorDesc = {};
  scissorDesc.FillMode = D3D11_FILL_SOLID;
  scissorDesc.CullMode = D3D11_CULL_NONE;
  scissorDesc.FrontCounterClockwise = FALSE;
  scissorDesc.DepthBias = 0;
  scissorDesc.DepthBiasClamp = 0.0f;
  scissorDesc.SlopeScaledDepthBias = 0.0f;
  scissorDesc.DepthClipEnable = TRUE;
  scissorDesc.ScissorEnable = TRUE;
  scissorDesc.MultisampleEnable = FALSE;
  scissorDesc.AntialiasedLineEnable = FALSE;
  hr = presenter->d3dDevice->CreateRasterizerState(&scissorDesc, presenter->scissorRasterizerState.GetAddressOf());
  if (FAILED(hr)) return hr;

  ComPtr<IDXGIDevice> dxgiDevice;
  hr = presenter->d3dDevice.As(&dxgiDevice);
  if (FAILED(hr)) return hr;

  ComPtr<IDXGIAdapter> dxgiAdapter;
  hr = dxgiDevice->GetAdapter(dxgiAdapter.GetAddressOf());
  if (FAILED(hr)) return hr;

  ComPtr<IDXGIFactory2> dxgiFactory;
  hr = dxgiAdapter->GetParent(__uuidof(IDXGIFactory2), reinterpret_cast<void**>(dxgiFactory.GetAddressOf()));
  if (FAILED(hr)) return hr;

  DXGI_SWAP_CHAIN_DESC1 swapDesc = {};
  swapDesc.Width = static_cast<UINT>(CompositionRenderWidth(presenter));
  swapDesc.Height = static_cast<UINT>(CompositionRenderHeight(presenter));
  swapDesc.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
  swapDesc.Stereo = FALSE;
  swapDesc.SampleDesc.Count = 1;
  swapDesc.SampleDesc.Quality = 0;
  swapDesc.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
  swapDesc.BufferCount = 2;
  swapDesc.Scaling = DXGI_SCALING_STRETCH;
  swapDesc.SwapEffect = DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL;
  // DirectComposition composition swapchains are stable with premultiplied alpha
  // in the validated 4C.2B/4Final path. The copy shader writes alpha=1.
  swapDesc.AlphaMode = DXGI_ALPHA_MODE_PREMULTIPLIED;

  hr = dxgiFactory->CreateSwapChainForComposition(
    presenter->d3dDevice.Get(),
    &swapDesc,
    nullptr,
    presenter->swapChain.GetAddressOf());
  if (FAILED(hr)) return hr;

  hr = DCompositionCreateDevice(
    dxgiDevice.Get(),
    __uuidof(IDCompositionDevice),
    reinterpret_cast<void**>(presenter->dcompDevice.GetAddressOf()));
  if (FAILED(hr)) return hr;

  hr = presenter->dcompDevice->CreateTargetForHwnd(presenter->hwnd, TRUE, presenter->dcompTarget.GetAddressOf());
  if (FAILED(hr)) return hr;

  hr = presenter->dcompDevice->CreateVisual(presenter->rootVisual.GetAddressOf());
  if (FAILED(hr)) return hr;

  hr = presenter->dcompDevice->CreateVisual(presenter->materialVisual.GetAddressOf());
  if (FAILED(hr)) return hr;

  hr = ApplyMaterialVisualScale(presenter);
  if (FAILED(hr)) return hr;

  hr = presenter->materialVisual->SetContent(presenter->swapChain.Get());
  if (FAILED(hr)) return hr;

  hr = presenter->rootVisual->AddVisual(presenter->materialVisual.Get(), FALSE, nullptr);
  if (FAILED(hr)) return hr;

  hr = presenter->dcompTarget->SetRoot(presenter->rootVisual.Get());
  if (FAILED(hr)) return hr;

  hr = SetPanelLayout(
    presenter,
    presenter->currentMaterialX,
    presenter->currentMaterialY,
    presenter->currentPanelX,
    presenter->currentPanelY,
    presenter->currentPanelWidth,
    presenter->currentPanelHeight,
    presenter->currentRadius,
    true);
  if (FAILED(hr)) return hr;

  return S_OK;
}

HRESULT InitializePresenter(Presenter* presenter, HWND hwnd, int materialWidth, int materialHeight, int materialX, int materialY, int panelX, int panelY, int panelWidth, int panelHeight, int radius) {
  if (!presenter || !hwnd || materialWidth <= 0 || materialHeight <= 0 || panelWidth <= 0 || panelHeight <= 0) {
    return E_INVALIDARG;
  }

  presenter->hwnd = hwnd;
  presenter->materialWidth = materialWidth;
  presenter->materialHeight = materialHeight;
  presenter->currentMaterialX = materialX;
  presenter->currentMaterialY = materialY;
  presenter->currentSourceX = materialX;
  presenter->currentSourceY = materialY;
  presenter->sourceWidth = materialWidth;
  presenter->sourceHeight = materialHeight;
  presenter->currentPanelX = panelX;
  presenter->currentPanelY = panelY;
  presenter->currentPanelWidth = panelWidth;
  presenter->currentPanelHeight = panelHeight;
  presenter->currentRadius = radius;
  presenter->visibleMaterialX = materialX;
  presenter->visibleMaterialY = materialY;
  presenter->visiblePanelX = panelX;
  presenter->visiblePanelY = panelY;
  presenter->presentedFrameCanFollowPanel = false;
  presenter->heldFrameCanFollowPanel = false;

  return InitializeDeviceResources(presenter, nullptr);
}

}  // namespace

extern "C" __declspec(dllexport) HRESULT __stdcall DcompHostPresenterCreate(
  HWND hwnd,
  int materialWidth,
  int materialHeight,
  int materialX,
  int materialY,
  int panelX,
  int panelY,
  int panelWidth,
  int panelHeight,
  int radius,
  Presenter** outPresenter) {
  if (!outPresenter) {
    return E_POINTER;
  }

  *outPresenter = nullptr;
  Presenter* presenter = new (std::nothrow) Presenter();
  if (!presenter) {
    return E_OUTOFMEMORY;
  }

  HRESULT hr = InitializePresenter(presenter, hwnd, materialWidth, materialHeight, materialX, materialY, panelX, panelY, panelWidth, panelHeight, radius);
  if (FAILED(hr)) {
    delete presenter;
    return hr;
  }

  *outPresenter = presenter;
  return S_OK;
}

extern "C" __declspec(dllexport) HRESULT __stdcall DcompHostPresenterSetLayout(
  Presenter* presenter,
  int materialX,
  int materialY,
  int panelX,
  int panelY,
  int width,
  int height,
  int radius) {
  return SetPanelLayout(presenter, materialX, materialY, panelX, panelY, width, height, radius, true);
}

extern "C" __declspec(dllexport) HRESULT __stdcall DcompHostPresenterSetLayoutDeferred(
  Presenter* presenter,
  int materialX,
  int materialY,
  int panelX,
  int panelY,
  int width,
  int height,
  int radius) {
  return SetPanelLayout(presenter, materialX, materialY, panelX, panelY, width, height, radius, false);
}

extern "C" __declspec(dllexport) HRESULT __stdcall DcompHostPresenterSetMaterialRectDeferred(
  Presenter* presenter,
  int materialX,
  int materialY,
  int materialWidth,
  int materialHeight,
  int panelX,
  int panelY,
  int panelWidth,
  int panelHeight,
  int radius) {
  return SetMaterialRectDeferred(presenter, materialX, materialY, materialWidth, materialHeight, panelX, panelY, panelWidth, panelHeight, radius);
}

extern "C" __declspec(dllexport) HRESULT __stdcall DcompHostPresenterSetMaterialAndSourceRectDeferred(
  Presenter* presenter,
  int materialX,
  int materialY,
  int materialWidth,
  int materialHeight,
  int sourceX,
  int sourceY,
  int sourceWidth,
  int sourceHeight,
  int panelX,
  int panelY,
  int panelWidth,
  int panelHeight,
  int radius) {
  return SetMaterialAndSourceRectDeferred(
    presenter,
    materialX,
    materialY,
    materialWidth,
    materialHeight,
    sourceX,
    sourceY,
    sourceWidth,
    sourceHeight,
    panelX,
    panelY,
    panelWidth,
    panelHeight,
    radius);
}

extern "C" __declspec(dllexport) HRESULT __stdcall DcompHostPresenterPresentBgra(
  Presenter* presenter,
  const unsigned char* bgra,
  int width,
  int height,
  int stride) {
  if (!presenter || !bgra || width <= 0 || height <= 0 || stride < width * 4 || !presenter->copyPixelShader) {
    return E_INVALIDARG;
  }

  if (width != presenter->materialWidth || height != presenter->materialHeight) {
    return E_INVALIDARG;
  }

  HRESULT hr = EnsureMaterialTargets(presenter);
  if (FAILED(hr)) return hr;

  D3D11_TEXTURE2D_DESC textureDesc = Texture2DDesc(
    width,
    height,
    DXGI_FORMAT_B8G8R8A8_UNORM,
    D3D11_BIND_SHADER_RESOURCE);

  D3D11_SUBRESOURCE_DATA initialData = {};
  initialData.pSysMem = bgra;
  initialData.SysMemPitch = static_cast<UINT>(stride);

  ComPtr<ID3D11Texture2D> sourceTexture;
  hr = presenter->d3dDevice->CreateTexture2D(&textureDesc, &initialData, sourceTexture.GetAddressOf());
  if (FAILED(hr)) return hr;

  ComPtr<ID3D11ShaderResourceView> sourceView;
  hr = presenter->d3dDevice->CreateShaderResourceView(sourceTexture.Get(), nullptr, sourceView.GetAddressOf());
  if (FAILED(hr)) return hr;

  float clear[4] = {0, 0, 0, 0};
  presenter->d3dContext->ClearRenderTargetView(presenter->backBufferTarget.Get(), clear);

  MaterialConstants constants = {};
  SetPassSourceAndTarget(
    &constants,
    static_cast<float>(width),
    static_cast<float>(height),
    static_cast<float>(width),
    static_cast<float>(height));
  hr = DrawFullscreenPass(
    presenter,
    presenter->backBufferTarget.Get(),
    CompositionRenderWidth(presenter),
    CompositionRenderHeight(presenter),
    sourceView.Get(),
    presenter->copyPixelShader.Get(),
    constants);
  if (FAILED(hr)) return hr;

  hr = CaptureBackBufferForReadback(presenter);
  if (FAILED(hr)) return hr;

  hr = presenter->swapChain->Present(1, 0);
  if (FAILED(hr)) return hr;

  hr = MarkPresentedLayout(presenter, false);
  if (FAILED(hr)) return hr;
  return presenter->dcompDevice->Commit();
}

extern "C" __declspec(dllexport) HRESULT __stdcall DcompHostPresenterPresentBgraMaterial(
  Presenter* presenter,
  const unsigned char* bgra,
  int width,
  int height,
  int stride,
  int blurImplementation,
  int mode,
  int canFollowPanel,
  float blurRadius,
  float saturation,
  float exposure,
  float tintAlpha,
  float refractionHeight,
  float refractionAmount,
  float depthEffect,
  float contrast) {
  if (!presenter || !bgra || width <= 0 || height <= 0 || stride < width * 4) {
    return E_INVALIDARG;
  }
  if (width != FilterWidth(presenter) || height != FilterHeight(presenter)) {
    return E_INVALIDARG;
  }

  HRESULT hr = EnsureSameDeviceCrop(presenter, DXGI_FORMAT_B8G8R8A8_UNORM);
  if (FAILED(hr)) return hr;

  presenter->d3dContext->UpdateSubresource(
    presenter->cropTexture.Get(),
    0,
    nullptr,
    bgra,
    static_cast<UINT>(stride),
    0);

  hr = RenderTextureToBackBuffer(
    presenter,
    presenter->cropView.Get(),
    NormalizeBlurImplementation(blurImplementation),
    mode,
    blurRadius,
    saturation,
    exposure,
    tintAlpha,
    refractionHeight,
    refractionAmount,
    depthEffect,
    contrast,
    nullptr);
  if (FAILED(hr)) return hr;

  presenter->hasFullSourceCacheFrame = false;
  presenter->fullSourceCacheUsesSharedTexture = false;
  presenter->hasCachedMaterialFrame = true;
  presenter->cachedMaterialUsesSharedTexture = false;
  presenter->cachedMaterialFrameUsesFullSource = false;
  presenter->cachedBlurImplementation = NormalizeBlurImplementation(blurImplementation);

  hr = CaptureBackBufferForReadback(presenter);
  if (FAILED(hr)) return hr;

  hr = presenter->swapChain->Present(1, 0);
  if (FAILED(hr)) return hr;
  if (presenter->pendingVisualSwitch) {
    hr = presenter->materialVisual->SetContent(presenter->swapChain.Get());
    if (FAILED(hr)) return hr;
    hr = presenter->materialVisual->SetOffsetX(static_cast<float>(presenter->currentMaterialX));
    if (FAILED(hr)) return hr;
    hr = presenter->materialVisual->SetOffsetY(static_cast<float>(presenter->currentMaterialY));
    if (FAILED(hr)) return hr;
    presenter->pendingVisualSwitch = false;
    presenter->visibleSwapChainHold.Reset();
  }

  hr = MarkPresentedLayout(presenter, canFollowPanel != 0);
  if (FAILED(hr)) return hr;
  return presenter->dcompDevice->Commit();
}

extern "C" __declspec(dllexport) HRESULT __stdcall DcompHostPresenterPresentSurface(
  Presenter* presenter,
  IUnknown* direct3dSurface,
  int sourceX,
  int sourceY,
  int blurImplementation,
  int mode,
  int canFollowPanel,
  float blurRadius,
  float saturation,
  float exposure,
  float tintAlpha,
  float refractionHeight,
  float refractionAmount,
  float depthEffect,
  float contrast) {
  if (!presenter || !direct3dSurface || sourceX < 0 || sourceY < 0) {
    return E_INVALIDARG;
  }
  const int activeBlurImplementation = NormalizeBlurImplementation(blurImplementation);

  ComPtr<IDirect3DDxgiInterfaceAccessLocal> dxgiAccess;
  HRESULT hr = direct3dSurface->QueryInterface(__uuidof(IDirect3DDxgiInterfaceAccessLocal), reinterpret_cast<void**>(dxgiAccess.GetAddressOf()));
  if (FAILED(hr)) return hr;

  ComPtr<ID3D11Texture2D> sourceTexture;
  hr = dxgiAccess->GetInterface(__uuidof(ID3D11Texture2D), reinterpret_cast<void**>(sourceTexture.GetAddressOf()));
  if (FAILED(hr)) return hr;

  D3D11_TEXTURE2D_DESC sourceDesc = {};
  sourceTexture->GetDesc(&sourceDesc);
  const int cacheWidth = presenter->sourceWidth > 0 ? presenter->sourceWidth : presenter->materialWidth;
  const int cacheHeight = presenter->sourceHeight > 0 ? presenter->sourceHeight : presenter->materialHeight;
  if (sourceX + cacheWidth > static_cast<int>(sourceDesc.Width) ||
      sourceY + cacheHeight > static_cast<int>(sourceDesc.Height)) {
    return E_BOUNDS;
  }

  ComPtr<ID3D11Device> sourceDevice;
  sourceTexture->GetDevice(sourceDevice.GetAddressOf());
  if (!sourceDevice) {
    return E_FAIL;
  }

  D3D11_BOX sourceBox = {};
  sourceBox.left = static_cast<UINT>(sourceX);
  sourceBox.top = static_cast<UINT>(sourceY);
  sourceBox.front = 0;
  sourceBox.right = static_cast<UINT>(sourceX + cacheWidth);
  sourceBox.bottom = static_cast<UINT>(sourceY + cacheHeight);
  sourceBox.back = 1;

  const bool profile = ShouldProfilePresent(presenter);
  TimingSnapshot timing = {};
  double cpuStartMs = 0.0;
  double cpuInputCopyMs = 0.0;
  double cpuSharedSyncMs = 0.0;
  double cpuRenderMs = 0.0;
  double cpuPresentMs = 0.0;
  if (profile) {
    timing.size = sizeof(TimingSnapshot);
    timing.sequence = presenter->timingSequence + 1;
    timing.cachedPresent = 0;
    cpuStartMs = CpuNowMs();
  }

  ID3D11ShaderResourceView* shaderInputView = nullptr;
  IDXGIKeyedMutex* presenterSharedMutex = nullptr;
  const bool directLocalSource =
    sourceX == presenter->currentMaterialX &&
    sourceY == presenter->currentMaterialY &&
    cacheWidth == presenter->materialWidth &&
    cacheHeight == presenter->materialHeight;
  const bool sourceInsideMaterial =
    sourceX >= presenter->currentMaterialX &&
    sourceY >= presenter->currentMaterialY &&
    sourceX + cacheWidth <= presenter->currentMaterialX + presenter->materialWidth &&
    sourceY + cacheHeight <= presenter->currentMaterialY + presenter->materialHeight;
  const bool renderFromSourceCrop = directLocalSource || sourceInsideMaterial;
  if (SameComIdentity(presenter->d3dDevice.Get(), sourceDevice.Get())) {
    if (renderFromSourceCrop) {
      hr = EnsureSameDeviceCrop(presenter, sourceDesc.Format);
      if (FAILED(hr)) return hr;

      const double copyStartMs = profile ? CpuNowMs() : 0.0;
      presenter->d3dContext->CopySubresourceRegion(
        presenter->cropTexture.Get(),
        0,
        0,
        0,
        0,
        sourceTexture.Get(),
        0,
        &sourceBox);
      if (profile) {
        cpuInputCopyMs += CpuNowMs() - copyStartMs;
      }
      shaderInputView = presenter->cropView.Get();
      presenter->hasFullSourceCacheFrame = false;
      presenter->fullSourceCacheUsesSharedTexture = false;
    } else {
      hr = EnsureSameDeviceSourceCache(presenter, sourceDesc.Format);
      if (FAILED(hr)) return hr;

      const double copyStartMs = profile ? CpuNowMs() : 0.0;
      presenter->d3dContext->CopySubresourceRegion(
        presenter->sourceCacheTexture.Get(),
        0,
        0,
        0,
        0,
        sourceTexture.Get(),
        0,
        &sourceBox);
      hr = CopyCurrentMaterialFromFullSourceCache(presenter, sourceDesc.Format);
      if (profile) {
        cpuInputCopyMs += CpuNowMs() - copyStartMs;
      }
      if (FAILED(hr)) return hr;
      shaderInputView = presenter->cropView.Get();
      presenter->hasFullSourceCacheFrame = true;
      presenter->fullSourceCacheUsesSharedTexture = false;
    }
  } else {
    if (profile) {
      timing.usedSharedTexture = 1;
    }
    hr = renderFromSourceCrop
      ? EnsureSharedCrop(presenter, sourceDevice.Get(), sourceDesc.Format)
      : EnsureSharedSourceCache(presenter, sourceDevice.Get(), sourceDesc.Format);
    if (FAILED(hr)) return hr;

    double syncStartMs = profile ? CpuNowMs() : 0.0;
    hr = presenter->sharedSourceMutex->AcquireSync(0, 100);
    if (FAILED(hr)) return hr;
    if (profile) {
      cpuSharedSyncMs += CpuNowMs() - syncStartMs;
    }

    const double copyStartMs = profile ? CpuNowMs() : 0.0;
    presenter->sharedSourceContext->CopySubresourceRegion(
      presenter->sharedSourceTexture.Get(),
      0,
      0,
      0,
      0,
      sourceTexture.Get(),
      0,
      &sourceBox);
    presenter->sharedSourceContext->Flush();
    if (profile) {
      cpuInputCopyMs += CpuNowMs() - copyStartMs;
    }

    syncStartMs = profile ? CpuNowMs() : 0.0;
    hr = presenter->sharedSourceMutex->ReleaseSync(1);
    if (FAILED(hr)) return hr;
    if (profile) {
      cpuSharedSyncMs += CpuNowMs() - syncStartMs;
    }

    presenterSharedMutex = presenter->sharedPresenterMutex.Get();
    if (renderFromSourceCrop) {
      shaderInputView = presenter->sharedPresenterView.Get();
      presenter->hasFullSourceCacheFrame = false;
      presenter->fullSourceCacheUsesSharedTexture = false;
    } else {
      const double presenterSyncStartMs = profile ? CpuNowMs() : 0.0;
      hr = presenterSharedMutex->AcquireSync(1, 100);
      if (FAILED(hr)) return hr;
      if (profile) {
        cpuSharedSyncMs += CpuNowMs() - presenterSyncStartMs;
      }

      const double copyStartMs = profile ? CpuNowMs() : 0.0;
      hr = CopyCurrentMaterialFromFullSourceCache(presenter, sourceDesc.Format);
      if (profile) {
        cpuInputCopyMs += CpuNowMs() - copyStartMs;
      }

      const double presenterReleaseStartMs = profile ? CpuNowMs() : 0.0;
      HRESULT releaseHr = presenterSharedMutex->ReleaseSync(0);
      if (profile) {
        cpuSharedSyncMs += CpuNowMs() - presenterReleaseStartMs;
      }
      if (SUCCEEDED(hr) && FAILED(releaseHr)) return releaseHr;
      if (FAILED(hr)) return hr;

      presenterSharedMutex = nullptr;
      shaderInputView = presenter->cropView.Get();
      presenter->hasFullSourceCacheFrame = true;
      presenter->fullSourceCacheUsesSharedTexture = true;
    }
  }

  if (presenterSharedMutex) {
    const double syncStartMs = profile ? CpuNowMs() : 0.0;
    hr = presenterSharedMutex->AcquireSync(1, 100);
    if (FAILED(hr)) return hr;
    if (profile) {
      cpuSharedSyncMs += CpuNowMs() - syncStartMs;
    }
  }

  const double renderStartMs = profile ? CpuNowMs() : 0.0;
  hr = RenderTextureToBackBuffer(
    presenter,
    shaderInputView,
    activeBlurImplementation,
    mode,
    blurRadius,
    saturation,
    exposure,
    tintAlpha,
    refractionHeight,
    refractionAmount,
    depthEffect,
    contrast,
    profile ? &timing : nullptr);
  if (profile) {
    cpuRenderMs = CpuNowMs() - renderStartMs;
  }
  if (presenterSharedMutex) {
    const double syncStartMs = profile ? CpuNowMs() : 0.0;
    HRESULT releaseHr = presenterSharedMutex->ReleaseSync(0);
    if (profile) {
      cpuSharedSyncMs += CpuNowMs() - syncStartMs;
    }
    if (SUCCEEDED(hr) && FAILED(releaseHr)) return releaseHr;
  }
  if (FAILED(hr)) return hr;

  presenter->hasCachedMaterialFrame = true;
  presenter->cachedMaterialUsesSharedTexture = presenterSharedMutex != nullptr;
  presenter->cachedMaterialFrameUsesFullSource = !renderFromSourceCrop;
  presenter->cachedBlurImplementation = activeBlurImplementation;

  hr = CaptureBackBufferForReadback(presenter);
  if (FAILED(hr)) return hr;

  const double presentStartMs = profile ? CpuNowMs() : 0.0;
  hr = presenter->swapChain->Present(1, 0);
  if (FAILED(hr)) return hr;
  if (presenter->pendingVisualSwitch) {
    hr = presenter->materialVisual->SetContent(presenter->swapChain.Get());
    if (FAILED(hr)) return hr;
    hr = presenter->materialVisual->SetOffsetX(static_cast<float>(presenter->currentMaterialX));
    if (FAILED(hr)) return hr;
    hr = presenter->materialVisual->SetOffsetY(static_cast<float>(presenter->currentMaterialY));
    if (FAILED(hr)) return hr;
    presenter->pendingVisualSwitch = false;
    presenter->visibleSwapChainHold.Reset();
  }
  hr = MarkPresentedLayout(presenter, canFollowPanel != 0);
  if (FAILED(hr)) return hr;
  hr = presenter->dcompDevice->Commit();
  if (FAILED(hr)) return hr;
  if (profile) {
    cpuPresentMs = CpuNowMs() - presentStartMs;
    timing.cpuInputCopyMs = cpuInputCopyMs;
    timing.cpuSharedSyncMs = cpuSharedSyncMs;
    timing.cpuRenderMs = cpuRenderMs;
    timing.cpuPresentMs = cpuPresentMs;
    timing.cpuTotalMs = CpuNowMs() - cpuStartMs;
    presenter->timingSequence = timing.sequence;
    presenter->lastTiming = timing;
  }

  return S_OK;
}

extern "C" __declspec(dllexport) HRESULT __stdcall DcompHostPresenterPresentCached(
  Presenter* presenter,
  int blurImplementation,
  int mode,
  int canFollowPanel,
  float blurRadius,
  float saturation,
  float exposure,
  float tintAlpha,
  float refractionHeight,
  float refractionAmount,
  float depthEffect,
  float contrast) {
  if (!presenter || presenter->pendingVisualSwitch || !presenter->hasCachedMaterialFrame) {
    return S_FALSE;
  }

  const int activeBlurImplementation = NormalizeBlurImplementation(blurImplementation);
  const bool rawSource = blurRadius <= 0.001f;
  const bool fullSourceCached = presenter->cachedMaterialFrameUsesFullSource;
  const bool reblurFromCachedRaw =
    !rawSource &&
    !fullSourceCached &&
    activeBlurImplementation != presenter->cachedBlurImplementation;
  const bool cachedDualBlur = activeBlurImplementation == BlurImplementationDual;
  const bool hasCachedSource =
    fullSourceCached
      ? (presenter->hasFullSourceCacheFrame &&
         (presenter->fullSourceCacheUsesSharedTexture ? presenter->sharedPresenterTexture.Get() != nullptr : presenter->sourceCacheTexture.Get() != nullptr))
      : rawSource || reblurFromCachedRaw
      ? (presenter->cachedMaterialUsesSharedTexture ? presenter->sharedPresenterView.Get() != nullptr : presenter->cropView.Get() != nullptr)
      : cachedDualBlur
      ? presenter->upsampleHalfView.Get() != nullptr
      : presenter->blurTempBView.Get() != nullptr;
  if (!hasCachedSource || !presenter->backBufferTarget) {
    return S_FALSE;
  }

  HRESULT hr = S_OK;
  const bool profile = ShouldProfilePresent(presenter);
  TimingSnapshot timing = {};
  double cpuStartMs = 0.0;
  double cpuInputCopyMs = 0.0;
  double cpuSharedSyncMs = 0.0;
  double cpuRenderMs = 0.0;
  double cpuPresentMs = 0.0;
  if (profile) {
    timing.size = sizeof(TimingSnapshot);
    timing.sequence = presenter->timingSequence + 1;
    timing.cachedPresent = 1;
    timing.usedSharedTexture =
      (fullSourceCached ? presenter->fullSourceCacheUsesSharedTexture : presenter->cachedMaterialUsesSharedTexture) ? 1 : 0;
    cpuStartMs = CpuNowMs();
  }

  if (fullSourceCached) {
    if (presenter->inputFormat == DXGI_FORMAT_UNKNOWN) {
      return S_FALSE;
    }

    IDXGIKeyedMutex* fullSourceMutex =
      presenter->fullSourceCacheUsesSharedTexture
        ? presenter->sharedPresenterMutex.Get()
        : nullptr;
    if (fullSourceMutex) {
      const double syncStartMs = profile ? CpuNowMs() : 0.0;
      hr = fullSourceMutex->AcquireSync(0, 100);
      if (FAILED(hr)) return hr;
      if (profile) {
        cpuSharedSyncMs += CpuNowMs() - syncStartMs;
      }
    }

    const double copyStartMs = profile ? CpuNowMs() : 0.0;
    hr = CopyCurrentMaterialFromFullSourceCache(presenter, presenter->inputFormat);
    if (profile) {
      cpuInputCopyMs += CpuNowMs() - copyStartMs;
    }

    if (fullSourceMutex) {
      const double syncStartMs = profile ? CpuNowMs() : 0.0;
      HRESULT releaseHr = fullSourceMutex->ReleaseSync(0);
      if (profile) {
        cpuSharedSyncMs += CpuNowMs() - syncStartMs;
      }
      if (SUCCEEDED(hr) && FAILED(releaseHr)) return releaseHr;
    }
    if (FAILED(hr)) return hr;
  }

  const double renderStartMs = profile ? CpuNowMs() : 0.0;
  if (fullSourceCached) {
    hr = RenderTextureToBackBuffer(
      presenter,
      presenter->cropView.Get(),
      activeBlurImplementation,
      mode,
      blurRadius,
      saturation,
      exposure,
      tintAlpha,
      refractionHeight,
      refractionAmount,
      depthEffect,
      contrast,
      profile ? &timing : nullptr);
  } else {
    IDXGIKeyedMutex* cachedRawMutex =
      (rawSource || reblurFromCachedRaw) && presenter->cachedMaterialUsesSharedTexture
        ? presenter->sharedPresenterMutex.Get()
        : nullptr;
    if (cachedRawMutex) {
      hr = cachedRawMutex->AcquireSync(0, 100);
      if (FAILED(hr)) return hr;
    }
    if (reblurFromCachedRaw) {
      hr = RenderTextureToBackBuffer(
        presenter,
        presenter->cachedMaterialUsesSharedTexture ? presenter->sharedPresenterView.Get() : presenter->cropView.Get(),
        activeBlurImplementation,
        mode,
        blurRadius,
        saturation,
        exposure,
        tintAlpha,
        refractionHeight,
        refractionAmount,
        depthEffect,
        contrast,
        profile ? &timing : nullptr);
      if (SUCCEEDED(hr)) {
        presenter->cachedBlurImplementation = activeBlurImplementation;
      }
    } else {
      hr = RenderCachedFinalToBackBuffer(
        presenter,
        activeBlurImplementation,
        mode,
        blurRadius,
        saturation,
        exposure,
        tintAlpha,
        refractionHeight,
        refractionAmount,
        depthEffect,
        contrast,
        profile ? &timing : nullptr);
    }
    if (cachedRawMutex) {
      HRESULT releaseHr = cachedRawMutex->ReleaseSync(0);
      if (SUCCEEDED(hr) && FAILED(releaseHr)) return releaseHr;
    }
  }
  if (profile) {
    cpuRenderMs = CpuNowMs() - renderStartMs;
  }
  if (FAILED(hr)) return hr;

  hr = CaptureBackBufferForReadback(presenter);
  if (FAILED(hr)) return hr;

  const double presentStartMs = profile ? CpuNowMs() : 0.0;
  hr = presenter->swapChain->Present(0, 0);
  if (FAILED(hr)) return hr;
  hr = MarkPresentedLayout(presenter, canFollowPanel != 0);
  if (FAILED(hr)) return hr;
  hr = presenter->dcompDevice->Commit();
  if (FAILED(hr)) return hr;
  if (profile) {
    cpuPresentMs = CpuNowMs() - presentStartMs;
    timing.cpuInputCopyMs = cpuInputCopyMs;
    timing.cpuSharedSyncMs = cpuSharedSyncMs;
    timing.cpuRenderMs = cpuRenderMs;
    timing.cpuPresentMs = cpuPresentMs;
    timing.cpuTotalMs = CpuNowMs() - cpuStartMs;
    presenter->timingSequence = timing.sequence;
    presenter->lastTiming = timing;
  }
  return S_OK;
}

extern "C" __declspec(dllexport) HRESULT __stdcall DcompHostPresenterReadbackBgra(
  Presenter* presenter,
  unsigned char* bgra,
  int width,
  int height,
  int stride) {
  if (!presenter || !bgra || width <= 0 || height <= 0 || stride < width * 4) {
    return E_INVALIDARG;
  }
  if (width != presenter->materialWidth || height != presenter->materialHeight) {
    return E_INVALIDARG;
  }

  if (!presenter->readbackCacheTexture) {
    return S_FALSE;
  }

  D3D11_TEXTURE2D_DESC desc = {};
  presenter->readbackCacheTexture->GetDesc(&desc);
  if (desc.Width != static_cast<UINT>(CompositionRenderWidth(width)) ||
      desc.Height != static_cast<UINT>(CompositionRenderHeight(height))) {
    return E_FAIL;
  }

  D3D11_TEXTURE2D_DESC stagingDesc = desc;
  stagingDesc.BindFlags = 0;
  stagingDesc.MiscFlags = 0;
  stagingDesc.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
  stagingDesc.Usage = D3D11_USAGE_STAGING;

  ComPtr<ID3D11Texture2D> staging;
  HRESULT hr = presenter->d3dDevice->CreateTexture2D(&stagingDesc, nullptr, staging.GetAddressOf());
  if (FAILED(hr)) return hr;

  presenter->d3dContext->CopyResource(staging.Get(), presenter->readbackCacheTexture.Get());

  D3D11_MAPPED_SUBRESOURCE mapped = {};
  hr = presenter->d3dContext->Map(staging.Get(), 0, D3D11_MAP_READ, 0, &mapped);
  if (FAILED(hr)) return hr;

  for (int y = 0; y < height; ++y) {
    unsigned char* dst = bgra + static_cast<size_t>(y) * static_cast<size_t>(stride);
    for (int x = 0; x < width; ++x) {
      unsigned int b = 0;
      unsigned int g = 0;
      unsigned int r = 0;
      unsigned int a = 0;
      unsigned int count = 0;

      for (int sy = 0; sy < kCompositionScale; ++sy) {
        const int sourceY = y * kCompositionScale + sy;
        const unsigned char* row = static_cast<const unsigned char*>(mapped.pData) +
          static_cast<size_t>(sourceY) * static_cast<size_t>(mapped.RowPitch);
        for (int sx = 0; sx < kCompositionScale; ++sx) {
          const int sourceX = x * kCompositionScale + sx;
          const unsigned char* src = row + static_cast<size_t>(sourceX) * 4;
          b += src[0];
          g += src[1];
          r += src[2];
          a += src[3];
          ++count;
        }
      }

      dst[x * 4 + 0] = static_cast<unsigned char>((b + count / 2) / count);
      dst[x * 4 + 1] = static_cast<unsigned char>((g + count / 2) / count);
      dst[x * 4 + 2] = static_cast<unsigned char>((r + count / 2) / count);
      dst[x * 4 + 3] = static_cast<unsigned char>((a + count / 2) / count);
    }
  }

  presenter->d3dContext->Unmap(staging.Get(), 0);
  return S_OK;
}

extern "C" __declspec(dllexport) HRESULT __stdcall DcompHostPresenterGetLastTiming(
  Presenter* presenter,
  TimingSnapshot* outTiming) {
  if (!outTiming) {
    return E_POINTER;
  }

  std::memset(outTiming, 0, sizeof(TimingSnapshot));
  if (!presenter) {
    return E_INVALIDARG;
  }

  if (presenter->lastTiming.sequence == 0) {
    return S_FALSE;
  }

  *outTiming = presenter->lastTiming;
  return S_OK;
}

extern "C" __declspec(dllexport) void __stdcall DcompHostPresenterDestroy(Presenter* presenter) {
  delete presenter;
}
