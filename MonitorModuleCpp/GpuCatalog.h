#pragma once

#include "Models/MetricKind.h"

using namespace System;
using namespace System::Collections::Generic;

namespace MonitorModule
{
    /// <summary>
    /// GPU 适配器目录的统一展示口径：菜单、下拉与错误报告共用，
    /// 避免各处自行判断“降级卡”导致同一台机器显示结果不一致。
    /// </summary>
    public ref class GpuCatalog abstract sealed
    {
    public:
        /// <summary>
        /// 从完整目录里挑出可展示的适配器索引：
        /// - 名字唯一的卡一律保留（“暂时没有引擎实例”不等于降级，空闲的正常卡也会这样）；
        /// - 同名组只保留曾给出有效读数的卡，过滤掉恒为 null 的降级卡；
        /// - 整组都还没数据时先全留，等采样稳定再收敛。
        /// 索引保持目录原值，可直接对应采样数组与配置。
        /// </summary>
        static IReadOnlyList<int>^ GetUsableIndices(
            IReadOnlyList<String^>^ names,
            IReadOnlyCollection<int>^ activeIndices)
        {
            if (names == nullptr)
            {
                return gcnew List<int>();
            }

            HashSet<int>^ active = gcnew HashSet<int>();
            if (activeIndices != nullptr)
            {
                for each (int index in activeIndices)
                {
                    active->Add(index);
                }
            }

            List<int>^ usable = gcnew List<int>(names->Count);
            List<String^>^ groupOrder = gcnew List<String^>();

            for (int index = 0; index < names->Count; ++index)
            {
                String^ name = names[index] != nullptr ? names[index] : String::Empty;
                int existing = -1;
                for (int g = 0; g < groupOrder->Count; ++g)
                {
                    if (String::Equals(groupOrder[g], name, StringComparison::OrdinalIgnoreCase))
                    {
                        existing = g;
                        break;
                    }
                }

                if (existing < 0)
                {
                    groupOrder->Add(name);
                }
            }

            for each (String^ name in groupOrder)
            {
                List<int>^ members = gcnew List<int>();
                for (int index = 0; index < names->Count; ++index)
                {
                    String^ current = names[index] != nullptr ? names[index] : String::Empty;
                    if (String::Equals(current, name, StringComparison::OrdinalIgnoreCase))
                    {
                        members->Add(index);
                    }
                }

                if (members->Count == 1)
                {
                    usable->Add(members[0]);
                    continue;
                }

                List<int>^ activeMembers = gcnew List<int>();
                for each (int index in members)
                {
                    if (active->Contains(index))
                    {
                        activeMembers->Add(index);
                    }
                }

                if (activeMembers->Count > 0)
                {
                    usable->AddRange(activeMembers);
                }
                else
                {
                    usable->AddRange(members);
                }
            }

            usable->Sort();
            return usable->AsReadOnly();
        }
    };
}
