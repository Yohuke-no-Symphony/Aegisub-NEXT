namespace AegiNext.Speech;

public sealed record WhisperAccelerationPackage(WhisperModel Model, string Variant, string FileName, Uri Source,
    long ByteLength, string Sha256, long WeightsLength = 0, string? WeightsSha256 = null)
{
    public const string COREML = "coreml";
    public const string OPENVINO = "openvino";
    public const string VITISAI = "vitisai";

    public string TargetName => Variant switch
    {
        WhisperAccelerationPackage.COREML => Path.GetFileNameWithoutExtension(FileName),
        WhisperAccelerationPackage.VITISAI => $"ggml-{Model.Id}-encoder-vitisai.rai",
        WhisperAccelerationPackage.OPENVINO => $"ggml-{Model.Id}-encoder-openvino.xml",
        _ => throw new InvalidOperationException()
    };

    public static WhisperAccelerationPackage? Find(WhisperModel model, string variant)
    {
        if (model.IsLocal || WhisperModelCatalog.Find(model.Id) != model)
        {
            return null;
        }
        var family = model.Id.Split("-q", StringSplitOptions.None)[0];
        return (family, variant) switch
        {
            ("base", WhisperAccelerationPackage.COREML) => new(model, variant, "ggml-base-encoder.mlmodelc.zip",
                new(WhisperModelCatalog.GetDownloadUri(model), "ggml-base-encoder.mlmodelc.zip"), 37922638,
                "7e6ab77041942572f239b5b602f8aaa1c3ed29d73e3d8f20abea03a773541089"),
            ("base.en", WhisperAccelerationPackage.COREML) => new(model, variant, "ggml-base.en-encoder.mlmodelc.zip",
                new(WhisperModelCatalog.GetDownloadUri(model), "ggml-base.en-encoder.mlmodelc.zip"), 37950917,
                "8cf860309e2449e2bdc8be834cf838ab2565747ecc8c0ef914ef5975115e192b"),
            ("large-v1", WhisperAccelerationPackage.COREML) => new(model, variant, "ggml-large-v1-encoder.mlmodelc.zip",
                new(WhisperModelCatalog.GetDownloadUri(model), "ggml-large-v1-encoder.mlmodelc.zip"), 1177529527,
                "d10d24a4272572fee07843ffc2e4e4ceebd1d0b0831a142dd2fdb3d56d5bf56e"),
            ("large-v2", WhisperAccelerationPackage.COREML) => new(model, variant, "ggml-large-v2-encoder.mlmodelc.zip",
                new(WhisperModelCatalog.GetDownloadUri(model), "ggml-large-v2-encoder.mlmodelc.zip"), 1174643458,
                "c65d28737f51d09dff3b9da9d26c2ab6f5d82857c9b049ce383d64c2502a5541"),
            ("large-v3", WhisperAccelerationPackage.COREML) => new(model, variant, "ggml-large-v3-encoder.mlmodelc.zip",
                new(WhisperModelCatalog.GetDownloadUri(model), "ggml-large-v3-encoder.mlmodelc.zip"), 1175711232,
                "47837be7594a29429ec08620043390c4d6d467f8bd362df09e9390ace76a55a4"),
            ("large-v3-turbo", WhisperAccelerationPackage.COREML) => new(model, variant, "ggml-large-v3-turbo-encoder.mlmodelc.zip",
                new(WhisperModelCatalog.GetDownloadUri(model), "ggml-large-v3-turbo-encoder.mlmodelc.zip"), 1173393014,
                "84bedfe895bd7b5de6e8e89a0803dfc5addf8c0c5bc4c937451716bf7cf7988a"),
            ("medium", WhisperAccelerationPackage.COREML) => new(model, variant, "ggml-medium-encoder.mlmodelc.zip",
                new(WhisperModelCatalog.GetDownloadUri(model), "ggml-medium-encoder.mlmodelc.zip"), 567829413,
                "79b0b8d436d47d3f24dd3afc91f19447dd686a4f37521b2f6d9c30a642133fbd"),
            ("medium.en", WhisperAccelerationPackage.COREML) => new(model, variant, "ggml-medium.en-encoder.mlmodelc.zip",
                new(WhisperModelCatalog.GetDownloadUri(model), "ggml-medium.en-encoder.mlmodelc.zip"), 566993085,
                "cdc44fee3c62b5743913e3147ed75f4e8ecfb52dd7a0f0f7387094b406ff0ee6"),
            ("small", WhisperAccelerationPackage.COREML) => new(model, variant, "ggml-small-encoder.mlmodelc.zip",
                new(WhisperModelCatalog.GetDownloadUri(model), "ggml-small-encoder.mlmodelc.zip"), 163083239,
                "de43fb9fed471e95c19e60ae67575c2bf09e8fb607016da171b06ddad313988b"),
            ("small.en", WhisperAccelerationPackage.COREML) => new(model, variant, "ggml-small.en-encoder.mlmodelc.zip",
                new(WhisperModelCatalog.GetDownloadUri(model), "ggml-small.en-encoder.mlmodelc.zip"), 162952446,
                "b2ef1c506378b825b4b4341979a93e1656b5d6c129f17114cfb8fb78aabc2f89"),
            ("tiny", WhisperAccelerationPackage.COREML) => new(model, variant, "ggml-tiny-encoder.mlmodelc.zip",
                new(WhisperModelCatalog.GetDownloadUri(model), "ggml-tiny-encoder.mlmodelc.zip"), 15037446,
                "c88cbd2648e1f5415092bcf5256add463a0f19943e6938f46e8d4ffdebd47739"),
            ("tiny.en", WhisperAccelerationPackage.COREML) => new(model, variant, "ggml-tiny.en-encoder.mlmodelc.zip",
                new(WhisperModelCatalog.GetDownloadUri(model), "ggml-tiny.en-encoder.mlmodelc.zip"), 15034655,
                "82b32eef73c94bb0c432a776a047b757d9525c26d84038a15d8798d7c8d1ee58"),
            ("small", WhisperAccelerationPackage.VITISAI) => new(model, variant, "ggml-small-encoder-vitisai.rai",
                new("https://huggingface.co/amd/whisper-small-onnx-npu/resolve/066b086723c5da7f18d4838e88448ec81321fd81/ggml-small-encoder-vitisai.rai"),
                123362428, "03ee01732e2b6c46ebf3f5913703368b91eb3aef838b95babdc5a3ac98e1f161"),
            ("medium", WhisperAccelerationPackage.VITISAI) => new(model, variant, "ggml-medium-encoder-vitisai.rai",
                new("https://huggingface.co/amd/whisper-medium-onnx-npu/resolve/8d3f2be23b32c4082edeca14322de112f1f0d709/ggml-medium-encoder-vitisai.rai"),
                358710712, "62d40c5d0de4ad0f87f1c90eddabd46dd50e51f738b407fb55cdb68a85344e8f"),
            ("large-v3-turbo", WhisperAccelerationPackage.VITISAI) => new(model, variant, "ggml-large-v3-turbo-encoder-vitisai.rai",
                new("https://huggingface.co/amd/whisper-large-turbo-onnx-npu/resolve/149424fe9377d71dfbd474dddb2aa47bb53076db/ggml-large-v3-turbo-encoder-vitisai.rai"),
                742511232, "c73bbabc7210ccc64376e81bbffb5b397b6b4ff5f5020d5cca90ed815c6708d0"),
            ("base", WhisperAccelerationPackage.VITISAI) => new(model, variant, "ggml-base-encoder-vitisai.rai",
                new("https://huggingface.co/amd/whisper-base-onnx-npu/resolve/53b319489a56d56927b98d3855a26158f64b6507/ggml-base-encoder-vitisai.rai"),
                25399508, "adf0c707d29cf8e53fa08f9c0fb7d5fa5a337b216e8cbb3c6f66ea2aab00a145"),
            ("tiny", WhisperAccelerationPackage.VITISAI) => new(model, variant, "ggml-tiny-encoder-vitisai.rai",
                new("https://huggingface.co/amd/whisper-tiny-onnx-npu/resolve/4b8eefaf2357208772620a40bcf0e5250671511a/ggml-tiny-encoder-vitisai.rai"),
                11405672, "cbddaf952baf963cc08220c17a027d3110a62840dcd839ec39c7987b1172c1ea"),
            ("large-v3", WhisperAccelerationPackage.VITISAI) => new(model, variant, "ggml-large-v3-encoder-vitisai.rai",
                new("https://huggingface.co/amd/whisper-large-v3-onnx-npu/resolve/3126aba8f8c6a81b4f30821b3aac942b35464681/ggml-large-v3-encoder-vitisai.rai"),
                741558840, "1b0bdff756b39542af20b3a7af1ca85e4b1bec523bd0247023847a71ce879b08"),
            ("small.en", WhisperAccelerationPackage.VITISAI) => new(model, variant, "ggml-small-en-encoder-vitisai.rai",
                new("https://huggingface.co/amd/whisper-small-en-onnx-npu/resolve/2ee3e6a3be14f7730cb7b9bb19d7f7a3dfa89077/ggml-small-en-encoder-vitisai.rai"),
                112674728, "46dc365b92d2fc4a57f330ca4823687d512b71efafa386fb2475f8d4c48be7fc"),
            ("tiny", WhisperAccelerationPackage.OPENVINO) => new(model, variant, "openvino_encoder_model.xml + .bin",
                new("https://huggingface.co/OpenVINO/whisper-tiny-fp16-ov/resolve/44662d68573bd732e50fc295d1c1ec47e77f67df/openvino_encoder_model.xml"),
                165493 + 16416874, "8fd7714cbf8d87edd826eb058ae5cd2a82e0c568008155d78d428ef0a366d0e9",
                16416874, "3a5370a29ae8c03c1ec604414c2fafed0469ad7ff85a62c88e368ab7e1be6eb6"),
            ("base", WhisperAccelerationPackage.OPENVINO) => new(model, variant, "openvino_encoder_model.xml + .bin",
                new("https://huggingface.co/OpenVINO/whisper-base-fp16-ov/resolve/84fbe975a79a8c996fd32c036558f29e2db6670f/openvino_encoder_model.xml"),
                241299 + 41181290, "5920849e30a3af25bcb674c539862d418e1b7ba4fe666105fb66cfd97e4d450d",
                41181290, "9ee2fa771d004d1af47ffc7da0909f2025d43b7df05e5c92532d959b9c2db234"),
            ("small", WhisperAccelerationPackage.OPENVINO) => new(model, variant, "openvino_encoder_model.xml + .bin",
                new("https://huggingface.co/OpenVINO/whisper-small-fp16-ov/resolve/2410d022171ca8a97343182f88eec8807a324db9/openvino_encoder_model.xml"),
                469182 + 176308330, "6be017fe6d700dbcac71dbc888068afa9dcfaf0aaac17382314f96d87f965a02",
                176308330, "771c2f08bc68f51d19d0c1e5ce13111ed9828a7e475df98eddb4043dd756f3f2"),
            ("medium", WhisperAccelerationPackage.OPENVINO) => new(model, variant, "openvino_encoder_model.xml + .bin",
                new("https://huggingface.co/OpenVINO/whisper-medium-fp16-ov/resolve/eddc8397f55af66a5c4e411893e1b21caf187f0b/openvino_encoder_model.xml"),
                931771 + 614432874, "9a539021be2a7e39aa7a0a0fb58f74356200220bc0d78580ed0d7eaf8c85ffc8",
                614432874, "8784a18663a2794dfe89624e6f775de29fe24546acffc4da4fd8bb2b0173cf33"),
            ("large-v3", WhisperAccelerationPackage.OPENVINO) => new(model, variant, "openvino_encoder_model.xml + .bin",
                new("https://huggingface.co/OpenVINO/whisper-large-v3-fp16-ov/resolve/220761e60602a5ca694c409d5f424563b75d6820/openvino_encoder_model.xml"),
                1239276 + 1273938026, "d913c09a5c5c1f86e6b5dced2a44df0b69b9aacf8218451d9100ee4fa12dec3d",
                1273938026, "76de5b22435747d7f0d7f74b003acd23ab5c10b7e1198d36373cdf0f6975b630"),
            ("large-v3-turbo", WhisperAccelerationPackage.OPENVINO) => new(model, variant, "openvino_encoder_model.xml + .bin",
                new("https://huggingface.co/OpenVINO/whisper-large-v3-turbo-fp16-ov/resolve/0250c28d68c7c10d6b5cb39707e876c0c66ab6f8/openvino_encoder_model.xml"),
                1239274 + 1273938026, "7bd76d5bd60795243ef4aa06b111ea58936d2df59885022b72415d6038d36e28",
                1273938026, "d36aff56fa2215fd93ffe4e4eb17be8a97fbad16f97f6c96126d79161b5e9b83"),
            ("tiny.en", WhisperAccelerationPackage.OPENVINO) => new(model, variant, "openvino_encoder_model.xml + .bin",
                new("https://huggingface.co/OpenVINO/whisper-tiny.en-fp16-ov/resolve/82b00e6b7ce190802f654f891257ccdbc50faadb/openvino_encoder_model.xml"),
                165493 + 16416874, "8fd7714cbf8d87edd826eb058ae5cd2a82e0c568008155d78d428ef0a366d0e9",
                16416874, "59d8c23f934ec6ab02cd998aa949cd0546dcb99432dddaaa384bedceec942694"),
            ("small.en", WhisperAccelerationPackage.OPENVINO) => new(model, variant, "openvino_encoder_model.xml + .bin",
                new("https://huggingface.co/OpenVINO/whisper-small.en-fp16-ov/resolve/12c7b47492597de0a3b5b552cdb0e62c81d3679a/openvino_encoder_model.xml"),
                469182 + 176308330, "6be017fe6d700dbcac71dbc888068afa9dcfaf0aaac17382314f96d87f965a02",
                176308330, "dd8dad5b32a8b7e1fee1ff9fbc84b2ed2418fb351a9637983e0921f4b37fca8a"),
            ("base.en", WhisperAccelerationPackage.OPENVINO) => new(model, variant, "openvino_encoder_model.xml + .bin",
                new("https://huggingface.co/OpenVINO/whisper-base.en-fp16-ov/resolve/51c73092da9828e752decacb460aada348527803/openvino_encoder_model.xml"),
                241299 + 41181290, "5920849e30a3af25bcb674c539862d418e1b7ba4fe666105fb66cfd97e4d450d",
                41181290, "aefdc1665bf410d6c668d49d0e9440016a7e12a4e13234700ab982bf6a34c1ce"),
            ("medium.en", WhisperAccelerationPackage.OPENVINO) => new(model, variant, "openvino_encoder_model.xml + .bin",
                new("https://huggingface.co/OpenVINO/whisper-medium.en-fp16-ov/resolve/6d58674d6e92d11b724ba93f03be179a6db0d281/openvino_encoder_model.xml"),
                931771 + 614432874, "9a539021be2a7e39aa7a0a0fb58f74356200220bc0d78580ed0d7eaf8c85ffc8",
                614432874, "2d3b9ebc314b394940fabdff4a6d3cff8fea241fdd2b60f6d0107c3150e1b0a5"),
            _ => null
        };
    }
}
