// Copyright © 2019-2026 Sergii Artemenko
// 
// This file is part of the Xtate project. <https://xtate.net/>
// 
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU Affero General Public License as published
// by the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
// 
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU Affero General Public License for more details.
// 
// You should have received a copy of the GNU Affero General Public License
// along with this program.  If not, see <https://www.gnu.org/licenses/>.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Serilog.Core;
using Serilog.Events;
using Xtate.DataTypes;
using Xtate.IoC.Options;
using Xtate.Logging.Provider;
using Xtate.Logging.Serilog.Internal;
using Xtate.Logging.Serilog.Services;
using Xtate.StateMachine;

namespace Xtate.Logging.Serilog.Test;

[TestClass]
public class SerilogCoverageTest
{
	[TestMethod]
	public async Task WriterMapsLevelsExtractsExceptionAndEnrichesParameters()
	{
		var sink = new CollectingSink();
		using var writer = CreateWriter(sink);

		foreach (var level in new[] { Level.Info, Level.Warning, Level.Error, Level.Debug, Level.Trace, Level.Verbose })
		{
			Assert.IsTrue(writer.IsEnabled(typeof(SerilogCoverageTest), level));
			await writer.Write(typeof(SerilogCoverageTest), level, eventId: 7, message: null, parameters: null);
		}

		var exception = new InvalidOperationException("expected");
		var secondException = new ArgumentException("property");
		await writer.Write(
			typeof(SerilogCoverageTest),
			Level.Error,
			eventId: 8,
			message: "failure",
			[
				new LoggingParameter(name: "Exception", exception),
				new LoggingParameter(name: "Exception", secondException),
				new LoggingParameter(name: "Value", value: 42) { Namespace = "Machine" },
				new LoggingParameter(name: "Plain", value: "text")
			]);

		CollectionAssert.AreEqual(
			new[]
			{
				LogEventLevel.Information, LogEventLevel.Warning, LogEventLevel.Error,
				LogEventLevel.Debug, LogEventLevel.Debug, LogEventLevel.Verbose, LogEventLevel.Error
			},
			sink.Events.Select(static item => item.Level).ToArray());
		Assert.AreEqual(string.Empty, sink.Events[0].RenderMessage());
		var error = sink.Events[^1];
		Assert.AreSame(exception, error.Exception);
		Assert.IsTrue(error.Properties.ContainsKey("Machine_Value"));
		Assert.IsTrue(error.Properties.ContainsKey("Plain"));
		Assert.IsTrue(error.Properties.ContainsKey("Exception"));
		Assert.AreEqual(expected: "failure", error.RenderMessage());

		// ReSharper disable once AccessToDisposedClosure
		Assert.ThrowsExactly<InvalidOperationException>(() => writer.IsEnabled(typeof(SerilogCoverageTest), (Level)int.MaxValue));
	}

	[TestMethod]
	public async Task WriterKeepsEventIdLevelAndTheTextAsItIs()
	{
		var sink = new CollectingSink();
		using var writer = CreateWriter(sink);

		await writer.Write(typeof(SerilogCoverageTest), Level.Trace, eventId: 7, message: "state {Id} and {{braces}}", [new LoggingParameter(name: "Id", value: 1)]);

		var logEvent = sink.Events.Single();
		Assert.AreEqual(expected: "state {Id} and {{braces}}", logEvent.RenderMessage());
		Assert.AreEqual(expected: "7", logEvent.Properties["EventId"].ToString());
		Assert.AreEqual(expected: "\"Trace\"", logEvent.Properties["XtateLevel"].ToString());
		Assert.AreEqual($"\"{typeof(SerilogCoverageTest).FullName}\"", logEvent.Properties["SourceContext"].ToString());
	}

	[TestMethod]
	[DataRow("192.0.2.7")]
	[DataRow("2001:db8::7")]
	public async Task WriterWritesAnIpAddressAsItsText(string address)
	{
		var sink = new CollectingSink();
		using var writer = CreateWriter(sink);

		await writer.Write(typeof(SerilogCoverageTest), Level.Info, eventId: 7, message: "text", [new LoggingParameter(name: "remoteAddress", IPAddress.Parse(address))]);

		Assert.AreEqual($"\"{address}\"", sink.Events.Single().Properties["remoteAddress"].ToString());
	}

	[TestMethod]
	public void DestructuringOfAListThatContainsItselfEnds()
	{
		var list = new DataModelList { 1 };
		list.Add(list);

		list.Add(new DataModelList { { "parent", list } });

		Assert.IsTrue(new DestructuringPolicy().TryDestructure((DataModelValue)list, Mock.Of<ILogEventPropertyValueFactory>(), out var result));
		Assert.AreEqual(expected: "[1, \"...\", { parent: \"...\" }]", result.ToString());
	}

	[TestMethod]
	public void WriterUsesTheLevelSetForTheSource()
	{
		var options = new SerilogLoggingOptions();
		options.MinimumLevel.Warning().MinimumLevel.Override(typeof(SerilogCoverageTest).FullName!, LogEventLevel.Debug);
		using var writer = new SerilogLogWriter(Mock.Of<IOptions<SerilogLoggingOptions>>(item => item.Value == options));

		Assert.IsTrue(writer.IsEnabled(typeof(SerilogCoverageTest), Level.Debug));
		Assert.IsFalse(writer.IsEnabled(typeof(string), Level.Info));
	}

	[TestMethod]
	public async Task WriterDestructuresDataModelAndStateMachineValueShapes()
	{
		var sink = new CollectingSink();
		using var writer = CreateWriter(sink);
		var sequence = new DataModelList
					   {
						   DataModelValue.Undefined,
						   DataModelValue.Null,
						   "text",
						   3.5,
						   new DateTimeOffset(year: 2026, month: 8, day: 6, hour: 12, minute: 0, second: 0, TimeSpan.Zero),
						   true,
						   new DataModelList()
					   };
		var sparse = new DataModelList();
		sparse.SetLength(length: 3);
		var metadataList = new DataModelList { [0] = "first" };
		var rootMetadata = new DataModelList { ["kind"] = "root" };
		metadataList.SetMetadata(rootMetadata);
		metadataList.SetMetadata(index: 0, new DataModelList { ["kind"] = "entry" });
		var named = new DataModelList { { " ", "blank" } };

		await writer.Write(
			typeof(SerilogCoverageTest),
			Level.Info,
			eventId: 9,
			message: "values",
			[
				new LoggingParameter(name: "Sequence", sequence),
				new LoggingParameter(name: "Sparse", sparse),
				new LoggingParameter(name: "Metadata", metadataList),
				new LoggingParameter(name: "Named", named),
				new LoggingParameter(name: "Identifier", Identifier.FromString("state")),
				new LoggingParameter(name: "EventName", EventName.FromString("event.name")),
				new LoggingParameter(name: "Descriptor", EventDescriptor.FromString("event.*")),
				new LoggingParameter(name: "Unsupported", new object())
			]);

		var properties = sink.Events.Single().Properties;
		Assert.IsInstanceOfType<SequenceValue>(properties["Sequence"]);
		Assert.HasCount(expected: 3, Assert.IsInstanceOfType<SequenceValue>(properties["Sparse"]).Elements);
		Assert.IsInstanceOfType<StructureValue>(properties["Named"]);
		StringAssert.Contains(properties["Metadata"].ToString(), substring: ":(meta)");
		StringAssert.Contains(properties["Metadata"].ToString(), substring: "(meta)");
		Assert.AreEqual(expected: "\"state\"", properties["Identifier"].ToString());
		Assert.AreEqual(expected: "\"event.name\"", properties["EventName"].ToString());
		Assert.AreEqual(expected: "\"event.*\"", properties["Descriptor"].ToString());
	}

	private static SerilogLogWriter CreateWriter(CollectingSink sink)
	{
		var options = new SerilogLoggingOptions();
		options.MinimumLevel.Verbose().WriteTo.Sink(sink);
		var wrapper = new Mock<IOptions<SerilogLoggingOptions>>();
		wrapper.SetupGet(static item => item.Value).Returns(options);

		return new SerilogLogWriter(wrapper.Object);
	}

	private sealed class CollectingSink : ILogEventSink
	{
		public List<LogEvent> Events { get; } = [];

	#region Interface ILogEventSink

		public void Emit(LogEvent logEvent) => Events.Add(logEvent);

	#endregion
	}
}
