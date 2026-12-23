// MeanVC2 streaming inference. Adapted from kiarina/meanvc2_onnx
// tool/onnx_stream.py (Apache-2.0), see licenses/Attribution.txt.
// The C ABI keeps ONNX Runtime's C++ objects on one side of the boundary.
#include "onnxruntime_cxx_api.h"
#include <algorithm>
#include <array>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <memory>
#include <random>
#include <stdexcept>
#include <string>
#include <vector>
using F = std::vector<float>;
using V = Ort::Value;
using Args = std::vector<V>;
static Ort::Env &env() {
  static Ort::Env e(ORT_LOGGING_LEVEL_ERROR, "VoiceLab");
  return e;
}
static Ort::MemoryInfo &cpu() {
  static auto mem =
      Ort::MemoryInfo::CreateCpu(OrtArenaAllocator, OrtMemTypeDefault);
  return mem;
}
static V tensor(float *ptr, std::initializer_list<int64_t> dims) {
  size_t n = 1;
  for (auto d : dims)
    n *= d;
  static float dummy = 0;
  return V::CreateTensor<float>(cpu(), n ? ptr : &dummy, n, dims.begin(),
                                dims.size());
}
static V scalar(int64_t &x) {
  return V::CreateTensor<int64_t>(cpu(), &x, 1, nullptr, 0);
}
static F read(const V &v, size_t expected = 0) {
  auto n = v.GetTensorTypeAndShapeInfo().GetElementCount();
  if (expected && n != expected)
    throw std::runtime_error("Unexpected model output");
  auto p = v.GetTensorData<float>();
  return F(p, p + n);
}
struct Graph {
  Ort::Session model{nullptr};
  std::vector<std::string> names;
  std::vector<const char *> in, out;
  Graph(const wchar_t *file, int threads = 2) {
    Ort::SessionOptions opts;
    opts.SetIntraOpNumThreads(threads);
    opts.SetInterOpNumThreads(1);
    opts.AddConfigEntry("session.intra_op.allow_spinning", "0");
    opts.AddConfigEntry("session.inter_op.allow_spinning", "0");

    model = Ort::Session(env(), file, opts);
    Ort::AllocatorWithDefaultOptions a;
    auto count = model.GetInputCount();
    for (size_t i = 0; i < count; i++)
      names.emplace_back(model.GetInputNameAllocated(i, a).get());
    for (size_t i = 0; i < model.GetOutputCount(); i++)
      names.emplace_back(model.GetOutputNameAllocated(i, a).get());
    for (size_t i = 0; i < names.size(); i++)
      (i < count ? in : out).push_back(names[i].c_str());
  }
  Args run(Args &v) {
    if (v.size() != in.size())
      throw std::runtime_error("Invalid input count");
    return model.Run(Ort::RunOptions{nullptr}, in.data(), v.data(), v.size(),
                     out.data(), out.size());
  }
  Args one(V v) {
    Args a;
    a.push_back(std::move(v));
    return run(a);
  }
};
#define LAB extern "C" __declspec(dllexport)
static thread_local std::string error;
LAB const char *lab_error() { return error.c_str(); }
#ifdef PREPARE
LAB int prepare(float *wav, int len, float *result) {
  try {
    env().DisableTelemetryEvents();
    static Graph encoder(L"assets/speaker.int8.onnx", 4),
        gtm(L"assets/gtm.onnx");
    auto speaker = read(encoder.one(tensor(wav, {1, len}))[0], 256);
    auto mem = gtm.one(tensor(speaker.data(), {1, 256}));
    std::copy(speaker.begin(), speaker.end(), result);
    for (int j = 0; j < 2; j++) {
      auto v = read(mem.at(j), 8192);
      std::copy(v.begin(), v.end(), result + 256 + j * 8192);
    }
    return 0;
  } catch (const std::exception &e) {
    error = e.what();
    return -1;
  }
}
#else
struct Converter {
  Graph bank{L"models/fbank.onnx", 1}, asr{L"models/asr.int8.onnx"},
      dit{L"models/dit.int8.onnx"}, voc{L"models/vocos.int8.onnx"};
  std::mt19937 gen{47};
  std::normal_distribution<float> gaussian;
  F target, samples, features, previous, condition, noise, tail, last;
  F att = F(6 * 4 * 8 * 128), cnn = F(6 * 256 * 8);
  std::array<F, 8> caches;
  int64_t asrPos = 8, position = 0;
  int steps;
  Converter(const float *profile, int n)
      : target(profile, profile + 16640), steps(n) {}
  // The encoder emits four 40 ms tokens. Slide by three so synthesis
  // gets one 120 ms block every call. Roll the saved eight-token context
  // back by one token, since the fourth token is in the next input too.
  static void advance(F &state, const F &next, size_t width) {
    for (size_t i = 0; i < state.size(); i += 8 * width) {
      std::copy_n(state.data() + i + 3 * width, width, state.data() + i);
      std::copy_n(next.data() + i, 7 * width, state.data() + i + width);
    }
  }
  void encode(const float *audio, int len) {
    samples.insert(samples.end(), audio, audio + len);
    int frames = 1 + (int(samples.size()) - 400) / 160;
    F raw(frames * 400);
    for (int i = 0; i < frames; i++)
      for (int j = 0; j < 400; j++)
        raw[i * 400 + j] = samples[i * 160 + j] * 32768.f;
    samples.erase(samples.begin(), samples.begin() + frames * 160);
    auto fb = read(bank.one(tensor(raw.data(), {frames, 400}))[0], frames * 80);
    features.insert(features.end(), fb.begin(), fb.end());
    if (features.size() < 19 * 80)
      return;
    if (asrPos >= 4000)
      asrPos = 8;
    int64_t keep = 8;
    Args a;
    a.push_back(tensor(features.data(), {1, 19, 80}));
    a.push_back(scalar(asrPos));
    a.push_back(scalar(keep));
    a.push_back(tensor(att.data(), {6, 4, 8, 128}));
    a.push_back(tensor(cnn.data(), {6, 1, 256, 8}));
    auto y = asr.run(a);
    advance(att, read(y.at(1), att.size()), 128);
    advance(cnn, read(y.at(2), cnn.size()), 1);
    asrPos += 3;
    features.erase(features.begin(), features.begin() + 12 * 80);
    auto bn = read(y.at(0), 1024);
    bool first = previous.empty();
    int fresh = first ? 16 : 12;
    previous.insert(previous.end(), bn.begin() + (first ? 0 : 256), bn.end());
    int rows = int(previous.size() / 256);
    for (int i = 1; i <= fresh; i++) {
      float x = i * (rows - 1) / float(fresh);
      int lo = std::min(int(x), rows - 2);
      float w = x - lo;
      for (int j = 0; j < 256; j++)
        condition.push_back(previous[256 * lo + j] * (1 - w) +
                            previous[256 * (lo + 1) + j] * w);
    }
    previous.erase(previous.begin(), previous.end() - 256);
  }
  void synth(F &result) {
    F x(16 * 80);
    for (auto &v : x)
      v = gaussian(gen);
    std::copy(noise.begin(), noise.end(), x.begin());
    noise.assign(x.end() - 320, x.end());
    if (position >= 4000) {
      position = 0;
      for (auto &c : caches)
        c.clear();
    }
    float dt = 1.f / steps;
    for (int i = 0; i < steps; i++) {
      float t = 1 - i * dt, r = std::max(0.f, t - dt);
      Args a;
      a.push_back(tensor(x.data(), {1, 16, 80}));
      a.push_back(tensor(&t, {1}));
      a.push_back(tensor(&r, {1}));
      a.push_back(tensor(condition.data(), {1, 16, 256}));
      a.push_back(tensor(target.data(), {1, 256}));
      for (int j = 0; j < 2; j++)
        a.push_back(tensor(target.data() + 256 + 8192 * j, {1, 32, 256}));
      a.push_back(scalar(position));
      for (auto &c : caches)
        a.push_back(tensor(c.data(), {1, 2, int64_t(c.size() / 128), 64}));
      auto y = dit.run(a);
      auto u = read(y.at(0), x.size());
      for (size_t j = 0; j < x.size(); j++)
        x[j] -= dt * u[j];
      if (i == steps - 1)
        for (int j = 0; j < 8; j++)
          caches[j] = read(y.at(j + 1));
    }
    position += 12;
    condition.erase(condition.begin(), condition.begin() + 12 * 256);
    int width = tail.empty() ? 12 : 14;
    F mel(80 * width);
    for (int c = 0; c < 80; c++)
      for (int i = 0; i < width; i++) {
        int k = i + 12 - width;
        mel[c * width + i] =
            k < 0 ? tail[(k + 2) * 80 + c] : .5f * (x[k * 80 + c] + 1.f);
      }
    tail.resize(160);
    for (int i = 0; i < 160; i++)
      tail[i] = .5f * (x[800 + i] + 1);
    auto wav =
        read(voc.one(tensor(mel.data(), {1, 80, width}))[0], 160 * (width - 1));
    if (!last.empty())
      for (int i = 0; i < 160; i++)
        wav[i] = (last[i] * (159 - i) + wav[i] * i) / 159.f;
    last.assign(wav.end() - 160, wav.end());
    result.insert(result.end(), wav.begin(), wav.end() - 160);
  }
};
LAB void *create_vc(const float *target, int steps) {
  try {
    env().DisableTelemetryEvents();
    return new Converter(target, steps);
  } catch (const std::exception &e) {
    error = e.what();
    return nullptr;
  }
}
LAB void close_vc(Converter *vc) { delete vc; }
LAB int process_vc(Converter *vc, const float *input, int len, float *output) {
  try {
    vc->encode(input, len);
    F result;
    while (vc->condition.size() >= 16 * 256)
      vc->synth(result);
    if (result.size() > 3840)
      throw std::runtime_error("Excess samples");
    std::copy(result.begin(), result.end(), output);
    return int(result.size());
  } catch (const std::exception &e) {
    error = e.what();
    return -1;
  }
}
#endif
