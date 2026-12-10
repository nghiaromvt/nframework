using System;
using System.Collections.Generic;
using UnityEngine;

namespace NFramework.Config.Sample
{
    [Serializable]
    public class SampleLevelData
    {
        [SerializeField] private int _levelId;
        [SerializeField] private string _levelName;
        [SerializeField] private int _recommendedPower;
        [SerializeField] private int _energyCost;
        [SerializeField] private bool _isBossLevel;
        [SerializeField] private List<string> _rewards = new();

        public int LevelId => _levelId;
        public string LevelName => _levelName;
        public int RecommendedPower => _recommendedPower;
        public int EnergyCost => _energyCost;
        public bool IsBossLevel => _isBossLevel;
        public IReadOnlyList<string> Rewards => _rewards;
    }

    [CreateAssetMenu(fileName = "SampleLevelConfigSO", menuName = "NFramework/Samples/Config/SampleLevelConfigSO")]
    public class SampleLevelConfigSO : TsvConfigSO<SampleLevelData>
    {
    }
}
