using Ecopath.EwE;
using Ecopath.EwE.Wrapper;
using Eii.ControlledVocabularies.Common;
using Eii.ControlledVocabularies.Core;
using EwECore;

public static class GroupSpeciesProportionsFactory
{
    /// <summary>
    /// 
    /// </summary>
    /// <param name="core"></param>
    /// <param name="iGroup"></param>
    /// <param name="mappings"></param>
    /// <param name="correctProportions">Correct taxon B proportions from the loaded core.</param>
    /// <returns></returns>
    public static GroupSpeciesProportions Create(IEwECore core, int iGroup, IEnumerable<MultiLevelKey> mappings, bool correctProportions)
    {
        cEcopathDataStructures pathDS = core.EcopathDataStructures;
        cEcospaceDataStructures spaceDS = core.EcospaceDataStructures;

        double PB = pathDS.PB[iGroup];
        double stepsPerYear = 1 / spaceDS.TimeStep;

        double r = 1.0 - Math.Exp(-PB / stepsPerYear);

        List<(int row, int col)> activeCells = new();
        for (int row = 1; row <= spaceDS.InRow; row++)
            for (int col = 1; col <= spaceDS.InCol; col++)
                if (spaceDS.Depth[row, col] > 0)
                    activeCells.Add((row, col));

        var props = new GroupSpeciesProportions(iGroup, r, activeCells);
        var group = core.get_EcopathGroupInputs(iGroup);

        foreach (EwEMapping key in mappings)
        {
            if (key.Index == iGroup)
            {
                IMultiLevelKeyField? code = key.GetField(SpeciesFields.SpeciesCode);
                if (code != null)
                {
                    // Look up taxon proportion from EwE core
                    float proportion = 1.0f; // Default proportion

                    if (correctProportions)
                    {
                        for (int iTaxon = 1; iTaxon <= group.NTaxon; iTaxon++)
                        {
                            cTaxon taxon = core.get_Taxon(group.get_iTaxon(iTaxon));
                            if (string.Compare(taxon.CodeFAO, code.Value, true) == 0)
                            {
                                proportion = taxon.PropB;
                                break;
                            }
                        }
                        key.Proportion = proportion;
                    }
                    props.RegisterSpecies(key);
                }
            }
        }

        return props;
    }
}
