using System;
using System.Collections.Generic;
using Unity.InferenceEngine;
using UnityEngine;

namespace Asl
{
    /// <summary>Runs the A-Z letter model on one rendered hand skeleton.</summary>
    public sealed class LetterClassifier : IDisposable
    {
        public const int ClassCount = 26;
        const int SmoothingWindow = 8;
        const float TFromAMinimumShare = 0.10f;

        /// <summary>The three most likely letters for the latest frame, for the debug panel.</summary>
        public string TopGuesses { get; private set; } = "";

        readonly Worker m_Worker;
        readonly Queue<float[]> m_History = new Queue<float[]>();

        public LetterClassifier()
        {
            var asset = Resources.Load<ModelAsset>("ASL/letter_model");
            if (asset == null)
                throw new InvalidOperationException("Missing model: ASL/letter_model");
            m_Worker = new Worker(ModelLoader.Load(asset), BackendType.CPU);
        }

        /// <summary>Raw scores for one 96x96 RGB image with values from 0 to 255.</summary>
        public float[] RunLogits(float[] image)
        {
            using var input = new Tensor<float>(
                new TensorShape(1, LetterSkeletonRenderer.InputSize, LetterSkeletonRenderer.InputSize, 3), image);
            m_Worker.Schedule(input);
            using var output = (m_Worker.PeekOutput("logits") as Tensor<float>).ReadbackAndClone();

            var logits = new float[ClassCount];
            for (var i = 0; i < ClassCount; i++)
                logits[i] = output[i];
            return logits;
        }

        /// <summary>Best letter over the last few frames, lower case, with its averaged probability.</summary>
        public (char letter, float confidence) Classify(float[] image)
        {
            var logits = RunLogits(image);
            var max = float.NegativeInfinity;
            foreach (var logit in logits)
                max = Mathf.Max(max, logit);

            var total = 0f;
            var probabilities = new float[ClassCount];
            for (var i = 0; i < ClassCount; i++)
            {
                probabilities[i] = Mathf.Exp(logits[i] - max);
                total += probabilities[i];
            }

            for (var i = 0; i < ClassCount; i++)
                probabilities[i] /= total;

            m_History.Enqueue(probabilities);
            if (m_History.Count > SmoothingWindow)
                m_History.Dequeue();

            var averages = new float[ClassCount];
            for (var i = 0; i < ClassCount; i++)
            {
                var sum = 0f;
                foreach (var frame in m_History)
                    sum += frame[i];
                averages[i] = sum / m_History.Count;
            }

            var order = new int[ClassCount];
            for (var i = 0; i < ClassCount; i++)
                order[i] = i;
            System.Array.Sort(order, (a, b) => averages[b].CompareTo(averages[a]));
            TopGuesses = $"{(char)('A' + order[0])} {averages[order[0]]:P0}, {(char)('A' + order[1])} {averages[order[1]]:P0}, {(char)('A' + order[2])} {averages[order[2]]:P0}";

            return ResolveLetter(averages);
        }

        /// <summary>
        /// The model tends to read a signed T as A, but with T or M taking a real share, while a
        /// real A is close to 100%. Measured on one signer's hand, so this may need adjusting.
        /// </summary>
        public static (char letter, float confidence) ResolveLetter(float[] averages)
        {
            var best = 0;
            for (var i = 1; i < averages.Length; i++)
            {
                if (averages[i] > averages[best])
                    best = i;
            }

            var a = averages['a' - 'a'];
            var tAndM = averages['t' - 'a'] + averages['m' - 'a'];
            if (best == 'a' - 'a' && tAndM >= TFromAMinimumShare)
                return ('t', a + tAndM);

            return ((char)('a' + best), averages[best]);
        }

        public void Reset() => m_History.Clear();

        public void Dispose() => m_Worker.Dispose();
    }
}
